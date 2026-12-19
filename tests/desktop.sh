#!/usr/bin/env bash
set -euo pipefail
if [[ -z "${XVFB_RUN_TMPDIR:-}" && "${XAUTHORITY:-}" != */xvfb-run.*/Xauthority ]]; then
    echo "Use dbus-run-session -- xvfb-run -a -s '-screen 0 1280x800x24 +extension COMPOSITE' bash tests/desktop.sh" >&2
    exit 2
fi
mkdir -p dist/screens
export XDG_CONFIG_HOME="$(mktemp -d)"
export LIBGL_ALWAYS_SOFTWARE=1
export XDG_CURRENT_DESKTOP=XFCE
export XDG_SESSION_TYPE=x11
pulseaudio --start --exit-idle-time=60
python3 - <<'PY' | pacat --playback --format=s16le --rate=44100 --channels=1 &
import math
import struct
import sys
tones = [60, 90, 130, 230, 380, 640, 1110, 1700, 3100, 4800, 7200]
block = b"".join(struct.pack("<h", int(sum(2100 * math.sin(i * 2 * math.pi * f / 44100)
                                           for f in tones))) for i in range(4410))
for _ in range(100):
    sys.stdout.buffer.write(block)
PY
xfwm4 --compositor=on >dist/wm.log 2>&1 &
sleep 2
xsetroot -solid '#323848'
/usr/bin/python3 tests/player.py >dist/player.log 2>&1 &
mushotbar --background >dist/app.log 2>&1 &
pid=$!
shot() { import -window root "dist/screens/$1.png"; }
trap 'shot final; cat dist/app.log dist/player.log dist/wm.log; kill "$pid" 2>/dev/null || true' EXIT
find_widget() { xdotool search --onlyvisible --name '^MusHotbar$' | head -1; }
for i in {1..20}; do
    kill -0 "$pid"
    if win=$(find_widget); then break; fi
    sleep .5
done
test -n "$win"
sleep 1
xdotool getwindowgeometry "$win"
xprop -id "$win" _NET_WM_STATE | tee dist/state.log
grep _NET_WM_STATE_SKIP_TASKBAR dist/state.log
pactl list short source-outputs | tee dist/spectrum.log
test -s dist/spectrum.log
sleep 1.5
shot compact
xdotool mousemove --window "$win" 170 30 click 1
sleep .7
shot expanded
test -z "$(pactl list short source-outputs)"
xdotool mousemove --window "$win" 244 145 click 1
xdotool mousemove --window "$win" 122 145 click 1
xdotool mousemove --window "$win" 181 102 click 1
xdotool mousemove --window "$win" 180 145 click 1
sleep 1
grep 'playing False' dist/player.log
grep next dist/player.log
grep previous dist/player.log
grep 'seek /track/1' dist/player.log
xdotool mousemove --window "$win" 171 38 click 1
sleep 2
find_widget
sleep 4
if find_widget; then exit 1; fi
dbus-send --session --print-reply --dest=org.mpris.MediaPlayer2.MusHotbarQA /org/mpris/MediaPlayer2 org.mpris.MediaPlayer2.Player.PlayPause
sleep 2
win=$(find_widget)
xdotool mousemove --window "$win" 145 33 mousedown 1 mousemove_relative -- 90 0 mouseup 1
sleep 1
if find_widget; then exit 1; fi
xdotool key ctrl+backslash
sleep 1
find_widget
if xdotool search --onlyvisible --name 'Spotify'; then exit 1; fi
xdotool key ctrl+backslash
sleep 1
xdotool search --onlyvisible --name 'Spotify'
shot spotify
xdotool key Escape
sleep .5
mushotbar
sleep 1
shot settings
wmctrl -l
settings=$(xdotool getactivewindow)
xprop -id "$settings" _NET_WM_NAME | grep 'MusHotbar'
test "$settings" != "$win"
test -n "$settings"
wmctrl -i -r "$settings" -b add,fullscreen
sleep 1.4
xprop -id "$settings" _NET_WM_STATE | grep _NET_WM_STATE_FULLSCREEN
if find_widget; then exit 1; fi
wmctrl -i -r "$settings" -b remove,fullscreen
sleep 2
find_widget
kill -0 "$pid"
echo 'OK Xfwm4, MPRIS, spectrum, pause grace, swipe, shortcut, Spotify, settings and fullscreen'
