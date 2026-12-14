using System.IO;
using System.Media;

namespace FocusTimer.Services;

public static class SoundService
{
    public static void PlayBreakChime(int volumePercent)
    {
        // Gentle descending/soothing major-7th chime (time to relax)
        PlayNotes(
            new (double Freq, double StartSec, double DurationSec)[]
            {
                (523.25, 0.00, 0.55), // C5
                (659.25, 0.14, 0.55), // E5
                (783.99, 0.28, 0.70), // G5
            },
            volumePercent);
    }

    public static void PlayFocusChime(int volumePercent)
    {
        // Bright crisp two-tone chime (back to focus)
        PlayNotes(
            new (double Freq, double StartSec, double DurationSec)[]
            {
                (587.33, 0.00, 0.40), // D5
                (880.00, 0.16, 0.65), // A5
            },
            volumePercent);
    }

    private static void PlayNotes((double Freq, double StartSec, double DurationSec)[] notes, int volumePercent)
    {
        if (volumePercent <= 0) return;

        Task.Run(() =>
        {
            try
            {
                byte[] wav = SynthesizeWav(notes, Math.Clamp(volumePercent, 0, 100) / 100.0);
                using var ms = new MemoryStream(wav);
                using var player = new SoundPlayer(ms);
                player.PlaySync();
            }
            catch
            {
                // Fallback quietly if audio device is unavailable
            }
        });
    }

    private static byte[] SynthesizeWav((double Freq, double StartSec, double DurationSec)[] notes, double gain)
    {
        const int sampleRate = 44100;
        double totalDuration = 0;
        foreach (var n in notes)
        {
            totalDuration = Math.Max(totalDuration, n.StartSec + n.DurationSec);
        }
        totalDuration += 0.05;

        int totalSamples = (int)(sampleRate * totalDuration);
        double[] mix = new double[totalSamples];

        foreach (var note in notes)
        {
            int startIdx = (int)(note.StartSec * sampleRate);
            int len = (int)(note.DurationSec * sampleRate);
            for (int i = 0; i < len && startIdx + i < totalSamples; i++)
            {
                double t = i / (double)sampleRate;
                double attack = Math.Min(1.0, t / 0.015);
                double decay = Math.Exp(-t * 4.8);
                double env = attack * decay;

                // Soft bell timbre: fundamental + gentle 2nd harmonic
                double wave =
                    Math.Sin(2.0 * Math.PI * note.Freq * t) * 0.78 +
                    Math.Sin(2.0 * Math.PI * note.Freq * 2.0 * t) * 0.18 +
                    Math.Sin(2.0 * Math.PI * note.Freq * 3.0 * t) * 0.04;

                mix[startIdx + i] += wave * env * 0.42;
            }
        }

        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms);

        int dataSize = totalSamples * 2;
        bw.Write("RIFF"u8.ToArray());
        bw.Write(36 + dataSize);
        bw.Write("WAVE"u8.ToArray());
        bw.Write("fmt "u8.ToArray());
        bw.Write(16);          // PCM chunk size
        bw.Write((short)1);    // PCM format
        bw.Write((short)1);    // Mono
        bw.Write(sampleRate);
        bw.Write(sampleRate * 2);
        bw.Write((short)2);    // Block align
        bw.Write((short)16);   // Bits per sample
        bw.Write("data"u8.ToArray());
        bw.Write(dataSize);

        for (int i = 0; i < totalSamples; i++)
        {
            double sample = Math.Clamp(mix[i] * gain, -0.98, 0.98);
            bw.Write((short)(sample * short.MaxValue));
        }

        return ms.ToArray();
    }
}
