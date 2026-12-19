using MusHotbar;
using SkiaSharp;

static void Check(bool ok, string name)
{
    if (!ok) throw new Exception(name);
}

var state = new CapsuleState();
state.Update(true, false, 0);
Check(!state.Visible(0), "idle");
state.Update(true, true, 1);
Check(state.Visible(1), "playing");
state.Toggle(5);
state.Update(true, false, 100);
Check(state.Visible(6000), "expanded pause");
state.Toggle(7000);
Check(state.Visible(11999) && !state.Visible(12000), "grace");
state.Update(true, true, 13000);
state.Toggle(14000);
state.PauseRequested(15000);
state.Toggle(15005);
state.Update(true, false, 15300);
Check(state.Visible(20004) && !state.Visible(20005), "delayed pause event");
state.Dismiss();
state.Update(false, false, 22000);
state.Update(true, true, 22100);
Check(!state.Visible(23000) && state.Restore(23000) && !state.Restore(23100), "restore takes one shortcut");
state.Fullscreen = true;
Check(!state.Visible(25000), "fullscreen");
state.Fullscreen = false;
Check(state.Visible(25000), "fullscreen exit");
Check(CapsuleState.IsSwipe(-52, 3) && CapsuleState.IsSwipe(50, 0) && !CapsuleState.IsSwipe(40, 0) && !CapsuleState.IsSwipe(60, 70), "swipes");
var data = new Dictionary<string, object>
{
    ["Metadata"] = new Dictionary<string, object>
    {
        ["xesam:title"] = "Sunset Drive",
        ["xesam:artist"] = new[] { "FM-84", "Guest" },
        ["mpris:length"] = 200000000L,
        ["mpris:trackid"] = "/track/1"
    },
    ["PlaybackStatus"] = "Playing",
    ["Position"] = 123000000L,
    ["CanSeek"] = true
};
var song = Snapshot.Parse("org.mpris.MediaPlayer2.test", data);
Check(song.State is { Playing: true, Seek: true, Length: 200, Position: 123 } && song.Artist == "FM-84, Guest", "MPRIS");
var spectrum = new Spectrum();
var bars = new float[Spectrum.Count];
for (int j = 0; j < 4096; j++) spectrum.Push((float)Math.Sin(2 * Math.PI * 440 * j / 44100), 44100);
spectrum.Read(bars);
Check(bars.Max() > .35, "FFT");
using var sample = new SKBitmap(32, 32);
var rand = new Random(40);
for (int i = 0; i < 256; i++)
{
    sample.Erase(new SKColor((byte)rand.Next(256), (byte)rand.Next(256), (byte)rand.Next(256)));
    var p = Palette.From(sample);
    Check((Palette.Light(p.Text) + .05) / (.05 + Math.Max(Palette.Light(p.CapsuleLeft), Palette.Light(p.CapsuleRight))) > 4.5, "palette");
}
Console.WriteLine("OK capsule, gestures, MPRIS, spectrum, 256 palettes");
await SpotifyChecks.TestApi();
