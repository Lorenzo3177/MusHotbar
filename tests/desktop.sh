#!/usr/bin/env bash
set -euo pipefail
mkdir -p dist/screens
export XDG_CONFIG_HOME="$(mktemp -d)"
export LIBGL_ALWAYS_SOFTWARE=1
export XDG_CURRENT_DESKTOP=XFCE
export XDG_SESSION_TYPE=x11
pulseaudio --start --exit-idle-time=-1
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
shot compact
xdotool mousemove --window "$win" 170 30 click 1
sleep .7
shot expanded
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
kill -0 "$pid"
echo 'OK Xfwm4, MPRIS, pause grace, swipe, shortcut, Spotify and settings'
