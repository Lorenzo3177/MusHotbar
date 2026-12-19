#!/usr/bin/env bash
set -euo pipefail
if [[ "${XAUTHORITY:-}" != */xvfb-run.*/Xauthority ]]; then
    echo "Use a private dbus-run-session and xvfb-run (1280x800)" >&2
    exit 2
fi
mode=${1:-off}
[[ "$mode" == on || "$mode" == off ]]
mkdir -p dist/screens
export XDG_CONFIG_HOME="$(mktemp -d)"
export LIBGL_ALWAYS_SOFTWARE=1 XDG_CURRENT_DESKTOP=XFCE XDG_SESSION_TYPE=x11
xfwm4 --compositor="$mode" >dist/wm.log 2>&1 &
sleep 2
xmessage -title Canvas -geometry 1200x650+15+0 -bg wheat Backdrop &
xmessage -title Second -geometry 220x180+50+310 -bg navy Second &
sleep 1
canvas=$(xdotool search --onlyvisible --name '^Canvas$' | head -1)
second=$(xdotool search --onlyvisible --name '^Second$' | head -1)
shot() { import -window root "dist/screens/$1.png"; }
# A coloured window behind the capsule catches black pixels even on a black root window.
shot before
pixel() { convert "dist/screens/$1.png" -format "%[pixel:p{$2}]" info:; }
unchanged() { test "$(pixel before "$2")" = "$(pixel "$1" "$2")"; }
/usr/bin/python3 tests/player.py >dist/player.log 2>&1 &
mushotbar --background >dist/app.log 2>&1 &
pid=$!
trap 'cat dist/app.log; kill "$pid" 2>/dev/null || true' EXIT
sleep 3
win=$(xdotool search --onlyvisible --name '^MusHotbar$' | head -1)
shot compact
xwininfo -id "$win" -shape | grep -F '218x40+73+12'
unchanged compact 640,140
unchanged compact 532,51
test "$(pixel before 640,42)" != "$(pixel compact 640,42)"
xdotool mousemove --window "$win" 170 30 click 1
sleep .8
shot expanded
xwininfo -id "$win" -shape | grep -F '360x166+2+12'
unchanged expanded 461,176
xdotool mousemove --window "$win" 170 30 click 1
sleep .6
mushotbar --spotify
sleep 1
spotify=$(xdotool getactivewindow)
mushotbar
sleep 1
settings=$(xdotool getactivewindow)
test "$settings" != "$spotify"
xprop -id "$spotify" _NET_WM_NAME | grep Spotify
xprop -id "$settings" _NET_WM_NAME | grep MusHotbar
xprop -id "$win" _NET_WM_WINDOW_TYPE | grep _NET_WM_WINDOW_TYPE_DOCK
for w in "$win" "$spotify" "$settings"; do
    state=$(xprop -id "$w" _NET_WM_STATE)
    grep _NET_WM_STATE_SKIP_TASKBAR <<<"$state"
    grep _NET_WM_STATE_SKIP_PAGER <<<"$state"
done
# Put all MusHotbar windows ahead of Second in the focus history.
xdotool windowactivate --sync "$second"
xdotool windowactivate --sync "$spotify"
xdotool windowactivate --sync "$settings"
xdotool windowactivate --sync "$canvas"
sleep .3
xdotool keydown Alt_L key Tab
sleep .5
shot switch
xdotool keyup Alt_L
sleep .5
test "$(xdotool getactivewindow)" = "$second"
echo "OK X11 shape, taskbar exclusion and Alt+Tab (compositor $mode)"
