"""Isolated test player on the temporary D-Bus session in CI."""
import dbus
import os
import dbus.service
import dbus.mainloop.glib
from gi.repository import GLib

dbus.mainloop.glib.DBusGMainLoop(set_as_default=True)
player = "org.mpris.MediaPlayer2.Player"


class TestPlayer(dbus.service.Object):
    playing = True

    @dbus.service.method("org.freedesktop.DBus.Properties", in_signature="s", out_signature="a{sv}")
    def GetAll(self, interface):
        assert interface == player
        return dict(PlaybackStatus="Playing" if self.playing else "Paused",
                    Metadata=dbus.Dictionary({"xesam:title": os.getenv("DEMO_TITLE", "Northern"),
                                              "xesam:artist": dbus.Array([os.getenv("DEMO_ARTIST", "MusHotbar")], signature="s"),
                                              "mpris:length": dbus.Int64(225000000),
                                              "mpris:trackid": dbus.ObjectPath("/track/1"),
                                              "mpris:artUrl": os.getenv("DEMO_ART", "file:///usr/share/icons/hicolor/256x256/apps/mushotbar.png")},
                                             signature="sv"),
                    CanPlay=True, CanPause=True, CanGoNext=True, CanGoPrevious=True,
                    CanSeek=True, Position=dbus.Int64(84000000))

    @dbus.service.method(player)
    def PlayPause(self):
        self.playing = not self.playing
        print("playing", self.playing, flush=True)

    @dbus.service.method(player)
    def Next(self):
        print("next", flush=True)

    @dbus.service.method(player)
    def Previous(self):
        print("previous", flush=True)

    @dbus.service.method(player, in_signature="ox")
    def SetPosition(self, track, value):
        print("seek", track, value, flush=True)


bus = dbus.SessionBus()
name = dbus.service.BusName("org.mpris.MediaPlayer2.MusHotbarQA", bus=bus)
service = TestPlayer(name, "/org/mpris/MediaPlayer2")
GLib.MainLoop().run()
