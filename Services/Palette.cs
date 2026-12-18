namespace MusHotbar;

internal record Palette(Color Left, Color Right, Color Text, Color Secondary, Color Start,
                        Color End, Color Edge, Color Rail, Color Hover, Color Pressed)
{
    public Color CapsuleLeft => Blend(Left, Gray(2), .34);
    public Color CapsuleRight => Blend(Right, Gray(2), .68);
    public static readonly Palette Neutral = Create(Gray(105), Gray(178));
    static Color Gray(byte level) => Color.FromRgb(level, level, level);
    static Color Blend(Color a, Color b, double weight, byte alpha = 255)
    {
        byte Mix(double from, double to) => (byte)Math.Round(from + (to - from) * weight);
        return Color.FromArgb(alpha, Mix(a.R, b.R), Mix(a.G, b.G), Mix(a.B, b.B));
    }

    internal static double Light(Color c)
    {
        static double Linear(byte v) => v <= 10 ? v / 3294.6 : Math.Pow((v / 255.0 + .055) / 1.055, 2.4);
        return .2126 * Linear(c.R) + .7152 * Linear(c.G) + .0722 * Linear(c.B);
    }

    static Palette Create(Color a, Color b)
    {
        // Keep the tonal hierarchy even on white, black and single-color art.
        static Color Tone(Color c, double min, double max)
        {
            double l = Light(c);
            if (l >= min && l <= max) return c;
            Color target = l < min ? Gray(255) : Gray(0);
            double lo = 0, hi = 1;
            for (int i = 0; i < 10; i++)
            {
                double mid = (lo + hi) / 2;
                double v = Light(Blend(c, target, mid));
                if (l < min ? v < min : v > max) lo = mid;
                else hi = mid;
            }
            return Blend(c, target, hi);
        }
        var x = Tone(a, .30, .45);
        var y = Tone(b, .59, .82);
        var ink = Blend(x, y, .42);
        var left = Blend(Tone(a, .08, .28), Gray(12), .59, 248);
        var right = Blend(Tone(b, .07, .25), Gray(10), .68, 244);
        return new(left, right, Blend(ink, Gray(255), .86), Blend(ink, Gray(255), .44),
                   x, y, Blend(x, y, .4, 92), Blend(ink, Gray(255), .18, 62),
                   Blend(x, y, .4, 40), Blend(x, y, .4, 85));
    }

    public static Palette From(BitmapSource image)
    {
        // Equal-area grid. Group near hues so a smooth sky is not outvoted by a logo.
        var bitmap = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        int w = bitmap.PixelWidth, h = bitmap.PixelHeight;
        byte[] raw = new byte[w * h * 4];
        bitmap.CopyPixels(raw, w * 4, 0);
        var bins = new (double R, double G, double B, double Weight)[27];
        for (int j = 0; j < 48; j++)
            for (int i = 0; i < 48; i++)
            {
                int p = 4 * ((j * h / 48) * w + i * w / 48);
                int r = raw[p + 2], g = raw[p + 1], b = raw[p];
                if (raw[p + 3] < 128) continue;
                int high = Math.Max(r, Math.Max(g, b)), low = Math.Min(r, Math.Min(g, b));
                double d = high - low;
                int index;
                if (d < 14) index = 24 + high / 86;
                else
                {
                    double hue = high == r ? (g - b) / d : high == g ? 2 + (b - r) / d : 4 + (r - g) / d;
                    index = ((int)Math.Round(hue * 4) + 24) % 24;
                }
                double weight = .16 + Math.Pow(d / 255, .8) * 2.8;
                ref var bin = ref bins[index];
                bin.R += r * weight; bin.G += g * weight; bin.B += b * weight; bin.Weight += weight;
            }
        var choices = bins.Where(v => v.Weight > 0).Select(v => (
            Tint: Color.FromRgb((byte)Math.Round(v.R / v.Weight), (byte)Math.Round(v.G / v.Weight),
                               (byte)Math.Round(v.B / v.Weight)), v.Weight)).OrderByDescending(v => v.Weight).ToArray();
        if (choices.Length == 0) return Neutral;
        var primary = choices[0];
        double Difference(Color c) => Math.Pow(c.R - primary.Tint.R, 2) +
            Math.Pow(c.G - primary.Tint.G, 2) + Math.Pow(c.B - primary.Tint.B, 2);
        var accent = choices.Where(c => c.Weight >= primary.Weight * .04)
            .MaxBy(c => Math.Sqrt(c.Weight) * Difference(c.Tint));
        return Create(primary.Tint, accent.Tint);
    }
}
