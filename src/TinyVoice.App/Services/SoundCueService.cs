using System.IO;
using System.Media;
using TinyVoice.Core.Abstractions;

namespace TinyVoice.App.Services;

/// <summary>
/// Plays lightweight synthesized audio chimes for dictation start, stop, and errors
/// without bundling any external audio files.
/// </summary>
public sealed class SoundCueService : ISoundCueService
{
    private readonly byte[] _startWav;
    private readonly byte[] _stopWav;
    private readonly byte[] _errorWav;

    public SoundCueService()
    {
        _startWav = SynthesizeTwoTone(587.33, 880.0, 0.055, 0.075, 0.14); // D5 -> A5 crisp rising chime
        _stopWav = SynthesizeTwoTone(783.99, 523.25, 0.05, 0.08, 0.13);  // G5 -> C5 soft falling chime
        _errorWav = SynthesizeTwoTone(293.66, 220.0, 0.07, 0.11, 0.14);  // subtle low warning
    }

    public void PlayStart() => PlayAsync(_startWav);
    public void PlayStop() => PlayAsync(_stopWav);
    public void PlayError() => PlayAsync(_errorWav);

    private static void PlayAsync(byte[] wav)
    {
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                using var ms = new MemoryStream(wav, writable: false);
                using var player = new SoundPlayer(ms);
                player.PlaySync();
            }
            catch
            {
                // Non-critical if audio device is unavailable
            }
        });
    }

    private static byte[] SynthesizeTwoTone(double freq1, double freq2, double dur1, double dur2, double volume)
    {
        const int sampleRate = 22050;
        var n1 = (int)(sampleRate * dur1);
        var n2 = (int)(sampleRate * dur2);
        var total = n1 + n2;
        var pcm = new byte[total * 2];

        for (var i = 0; i < total; i++)
        {
            var isFirst = i < n1;
            var localIdx = isFirst ? i : i - n1;
            var localCount = isFirst ? n1 : n2;
            var freq = isFirst ? freq1 : freq2;
            var t = localIdx / (double)sampleRate;
            var pos = localIdx / (double)localCount;

            // Smooth sine fade-in/out envelope eliminates clicks
            var env = Math.Sin(Math.PI * pos);
            var sample = Math.Sin(2.0 * Math.PI * freq * t) * env * volume;
            var s16 = (short)Math.Clamp(sample * 32767.0, short.MinValue, short.MaxValue);
            pcm[i * 2] = (byte)(s16 & 0xFF);
            pcm[i * 2 + 1] = (byte)((s16 >> 8) & 0xFF);
        }

        using var ms = new MemoryStream(44 + pcm.Length);
        using var bw = new BinaryWriter(ms);
        bw.Write("RIFF"u8);
        bw.Write(36 + pcm.Length);
        bw.Write("WAVE"u8);
        bw.Write("fmt "u8);
        bw.Write(16);
        bw.Write((short)1); // PCM
        bw.Write((short)1); // mono
        bw.Write(sampleRate);
        bw.Write(sampleRate * 2);
        bw.Write((short)2);
        bw.Write((short)16);
        bw.Write("data"u8);
        bw.Write(pcm.Length);
        bw.Write(pcm);
        return ms.ToArray();
    }
}
