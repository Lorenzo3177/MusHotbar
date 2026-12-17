using NAudio.Dsp;
using NAudio.Wave;

namespace MusHotbar;

internal sealed class Spectrum : IDisposable
{
    const int Size = 2048;
    public const int Count = 12;
    readonly float[] samples = new float[Size], peaks = new float[Count];
    readonly Complex[] fft = new Complex[Size];
    int used;
    WasapiLoopbackCapture? capture;
    long retry;
    volatile bool stopped;
    internal bool Capturing => capture != null;

    public void Start()
    {
        if (stopped) Dispose();
        if (capture != null || Environment.TickCount64 < retry) return;
        retry = Environment.TickCount64 + 5000;
        try
        {
            capture = new WasapiLoopbackCapture();
            capture.DataAvailable += Data;
            capture.RecordingStopped += Stopped;
            capture.StartRecording();
        }
        catch (Exception ex) { Log.Error(ex); Dispose(); retry = Environment.TickCount64 + 10000; }
    }

    void Stopped(object? sender, StoppedEventArgs args)
    {
        if (sender == capture) stopped = true;
    }

    void Data(object? sender, WaveInEventArgs args)
    {
        if (sender is not WasapiLoopbackCapture device || device != capture) return;
        var fmt = device.WaveFormat;
        int step = fmt.BitsPerSample / 8;
        var buffer = args.Buffer;
        for (int i = 0; i + fmt.BlockAlign <= args.BytesRecorded; i += fmt.BlockAlign)
        {
            float sample = 0;
            for (int channel = 0; channel < Math.Min(2, fmt.Channels); channel++)
            {
                int k = i + channel * step;
                sample += step switch
                {
                    4 when fmt.Encoding != WaveFormatEncoding.Pcm => BitConverter.ToSingle(buffer, k),
                    4 => BitConverter.ToInt32(buffer, k) / 2147483648f,
                    3 => ((buffer[k + 2] << 24) | (buffer[k + 1] << 16) | (buffer[k] << 8)) / 2147483648f,
                    2 => BitConverter.ToInt16(buffer, k) / 32768f,
                    _ => 0
                };
            }
            Push(sample / Math.Min(2, fmt.Channels), fmt.SampleRate);
        }
    }

    internal void Push(float sample, int rate)
    {
        samples[used++] = sample;
        if (used != Size) return;
        used = 0;
        for (int i = 0; i < Size; i++)
        {
            fft[i].X = (float)(samples[i] * FastFourierTransform.HannWindow(i, Size));
            fft[i].Y = 0;
        }
        FastFourierTransform.FFT(true, 11, fft);
        lock (peaks)
        {
            int from = 1;
            for (int j = 0; j < Count; j++)
            {
                int to = Math.Clamp((int)(55 * Math.Pow(240, (j + 1.0) / Count) * Size / rate), from + 1, Size / 2);
                float best = 0;
                for (int i = from; i < to; i++)
                    best = Math.Max(best, fft[i].X * fft[i].X + fft[i].Y * fft[i].Y);
                peaks[j] = Math.Max(peaks[j], Math.Clamp((MathF.Log10(best + 1e-10f) * 10 + 78) / 60, 0, 1));
                from = to;
            }
        }
    }

    public void Read(float[] bars)
    {
        lock (peaks)
        {
            for (int i = 0; i < Count; i++)
            {
                bars[i] += (peaks[i] - bars[i]) * (peaks[i] > bars[i] ? .65f : .19f);
                peaks[i] = 0;
            }
        }
    }

    public void Dispose()
    {
        var old = capture;
        capture = null;
        stopped = false;
        if (old == null) return;
        old.DataAvailable -= Data;
        old.RecordingStopped -= Stopped;
        try { old.Dispose(); } catch (Exception ex) { Log.Error(ex); }
        used = 0;
        retry = 0;
        lock (peaks) Array.Clear(peaks);
    }
}
