// Separate X connection so an occupied accelerator cannot change Avalonia's error handler.
#include <X11/Xlib.h>
#include <X11/Xutil.h>
#include <X11/XKBlib.h>
#include <X11/keysym.h>
#include <X11/Xatom.h>
#include <X11/extensions/shape.h>
#include <poll.h>
#include <stdio.h>
#include <stdlib.h>
#include <math.h>
#include <unistd.h>

static Display *d;
static Window root;
static Atom active, state, fullscreen;
static int busy, key;
static unsigned modifiers[] = {0, LockMask, Mod2Mask, LockMask | Mod2Mask};

static int trap(Display *display, XErrorEvent *error) {
    (void) display;
    if (error->error_code == BadAccess) busy = 1;
    return 0; // a window may disappear before the asynchronous request is delivered
}

static void bind_key(int enable) {
    busy = 0;
    for (int i = 0; i < 4; ++i) {
        unsigned mask = ControlMask | modifiers[i];
        if (enable) XGrabKey(d, key, mask, root, False, GrabModeAsync, GrabModeAsync);
        else XUngrabKey(d, key, mask, root);
    }
    XSync(d, False);
    if (busy && enable) { bind_key(0); puts("busy"); }
    else if (enable) puts("bound");
}

static unsigned long *property(Window w, Atom atom, Atom type, unsigned long *n) {
    Atom actual;
    int format;
    unsigned long left;
    unsigned char *data = NULL;
    if (XGetWindowProperty(d, w, atom, 0, 64, False, type, &actual, &format, n, &left, &data)
        != Success || actual != type || format != 32 || !*n) {
        if (data) XFree(data);
        return NULL;
    }
    return (unsigned long *)data;
}

static int is_fullscreen(int x, int y) {
    unsigned long n;
    Window *current = property(root, active, XA_WINDOW, &n);
    if (!current) return 0;
    Window w = *current;
    XFree(current);
    if (!w) return 0;
    Atom *list = property(w, state, XA_ATOM, &n);
    if (!list) return 0;
    int full = 0;
    for (unsigned long i = 0; i < n; ++i) if (list[i] == fullscreen) full = 1;
    XFree(list);
    XWindowAttributes attr;
    int left, top;
    Window child;
    return full && XGetWindowAttributes(d, w, &attr) &&
        XTranslateCoordinates(d, w, root, 0, 0, &left, &top, &child) &&
        left <= x && top <= y && left + attr.width > x && top + attr.height > y;
}

// Ask the WM to update both hints on mapped windows, including after a remap.
// Do not replace _NET_WM_STATE: Xfwm also stores the stacking mode there.
static void skip_lists(Window w) {
    XEvent e = {0};
    e.xclient.type = ClientMessage;
    e.xclient.window = w;
    e.xclient.message_type = state;
    e.xclient.format = 32;
    e.xclient.data.l[0] = 1; // _NET_WM_STATE_ADD
    e.xclient.data.l[1] = XInternAtom(d, "_NET_WM_STATE_SKIP_TASKBAR", False);
    e.xclient.data.l[2] = XInternAtom(d, "_NET_WM_STATE_SKIP_PAGER", False);
    e.xclient.data.l[3] = 1;
    XSendEvent(d, root, False, SubstructureRedirectMask | SubstructureNotifyMask, &e);
    XFlush(d);
}

// The effective input region is intersected with ShapeBounding by X11.
// ShapeInput alone leaves a black rectangular surface without a compositor.
static void drop(Window w, char *coords) {
    XPoint vertices[64];
    int count = 0, x, y, used;
    while (count < 64 && sscanf(coords, "%d %d%n", &x, &y, &used) == 2) {
        vertices[count++] = (XPoint){x, y};
        coords += used;
    }
    if (count < 3) return;
    Region path = XPolygonRegion(vertices, count, WindingRule);
    XShapeCombineRegion(d, w, ShapeBounding, 0, 0, path, ShapeSet);
    XDestroyRegion(path);
    XFlush(d);
}

static void shape(Window w, int x, int y, int width, int height, int r) {
    if (!w || width < 0 || height < 0 || height > 4096) return;
    if (r < 0 || width > 32767) return;
    if (r > height / 2) r = height / 2;
    if (r > width / 2) r = width / 2;
    XRectangle lines[4096];
    for (int i = 0; i < height; ++i) {
        double dy = fmax(0, r - fmin(i + .5, height - i - .5));
        int pad = (int)round(r - sqrt(r*r - dy*dy));
        lines[i] = (XRectangle){ x+pad, y+i, width-2*pad, 1 };
    }
    XShapeCombineRectangles(d, w, ShapeBounding, 0, 0, lines, height, ShapeSet, YXBanded);
    XFlush(d);
}

int main(void) {
    d = XOpenDisplay(NULL);
    if (!d) return 1;
    XSetErrorHandler(trap);
    root = DefaultRootWindow(d);
    active = XInternAtom(d, "_NET_ACTIVE_WINDOW", False);
    state = XInternAtom(d, "_NET_WM_STATE", False);
    fullscreen = XInternAtom(d, "_NET_WM_STATE_FULLSCREEN", False);
    Bool supported;
    XkbSetDetectableAutoRepeat(d, True, &supported);
    key = XKeysymToKeycode(d, XK_backslash);
    setbuf(stdout, NULL);
    setbuf(stdin, NULL);
    if (key) bind_key(1); else puts("busy");
    struct pollfd fds[] = {{STDIN_FILENO, POLLIN, 0}, {ConnectionNumber(d), POLLIN, 0}};
    int pressed = 0, last = -1;
    while (1) {
        while (XPending(d)) {
            XEvent e;
            XNextEvent(d, &e);
            if (e.type == KeyPress && !pressed) { puts("shortcut"); pressed = 1; }
            if (e.type == KeyRelease) pressed = 0;
        }
        if (poll(fds, 2, -1) < 0) break;
        if (fds[0].revents) {
            char line[1536];
            if (!fgets(line, sizeof(line), stdin)) break;
            unsigned long w;
            int x, y, width, height, radius;
            int offset;
            if (sscanf(line, "skip %lu", &w) == 1) skip_lists(w);
            if (sscanf(line, "drop %lu%n", &w, &offset) == 1) drop(w, line + offset);
            if (sscanf(line, "shape %lu %d %d %d %d %d", &w, &x, &y, &width, &height, &radius) == 6)
                shape(w, x, y, width, height, radius);
            if (sscanf(line, "check %d %d", &x, &y) == 2) {
                int full = is_fullscreen(x,y);
                if (full != last) { last = full; puts(full ? "fullscreen" : "desktop"); }
            }
            if (key && sscanf(line, "bind %d", &x) == 1) { pressed = 0; bind_key(x); }
        }
    }
    XCloseDisplay(d);
    return 0;
}
