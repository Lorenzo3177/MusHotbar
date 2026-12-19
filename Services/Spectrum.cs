using NAudio.Dsp;
using System.Diagnostics;
using System.Buffers.Binary;

namespace MusHotbar;

// PipeWire's PulseAudio bridge and PulseAudio both provide the default monitor.
internal sealed class Spectrum : IDisposable
{
    const int Size = 2048;
    public const int Count = 12;
    readonly float[] samples = new float[Size], peaks = new float[Count];
    readonly Complex[] fft = new Complex[Size];
    int used;
    CancellationTokenSource? active;
    public bool Running => active != null;

    internal void SetActive(bool enabled)
    {
        if (Running == enabled) return;
        if (!enabled) { Dispose(); return; }
        active = new();
        var token = active.Token;
        _ = Task.Run(() => Capture(token));
    }

    async Task Capture(CancellationToken token)
    {
        var bytes = new byte[2048];
        while (!token.IsCancellationRequested)
        {
            try
            {
                var info = new ProcessStartInfo("/usr/bin/parec",
                    "--device=@DEFAULT_MONITOR@ --format=s16le --channels=1 --rate=44100 --latency-msec=45 --raw")
                    { RedirectStandardOutput = true, UseShellExecute = false };
                using var process = Process.Start(info)!;
                using var stop = token.Register(() => { try { process.Kill(); } catch (InvalidOperationException) { } });
                try
                {
                    while (!token.IsCancellationRequested)
                    {
                        await process.StandardOutput.BaseStream.ReadExactlyAsync(bytes, token);
                        lock (peaks)
                        {
                            if (token.IsCancellationRequested) return;
                            for (int i = 0; i < bytes.Length; i += 2)
                                Push(BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(i)) / 32768f, 44100);
                        }
                    }
                }
                finally { if (!process.HasExited) process.Kill(); }
            }
            catch (Exception e) when (!token.IsCancellationRequested) { Log.Error(e); }
            catch (Exception) when (token.IsCancellationRequested) { return; }
            await Task.Delay(TimeSpan.FromSeconds(5), token);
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
        active?.Cancel();
        active?.Dispose();
        active = null;
        lock (peaks) { used = 0; Array.Clear(peaks); }
    }
}
