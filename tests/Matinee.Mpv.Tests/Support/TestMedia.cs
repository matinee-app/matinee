using System.Text;

namespace Matinee.Mpv.Tests.Support;

/// <summary>Small media files generated in memory, so the mpv tests need no fixtures.</summary>
public static class TestMedia
{
    /// <summary>A 16-bit 8 kHz WAV, mono or 5.1 with 6 channels: silent, or with every sample at <paramref name="level"/>
    /// (a constant, so nothing is heard even if it does reach a speaker).</summary>
    public static byte[] Wav(double seconds, short channels = 1, double level = 0)
    {
        const int rate = 8000;
        var samples = (int)(rate * seconds);
        var dataBytes = samples * 2 * channels;
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write("RIFF"u8);
        w.Write(36 + dataBytes);
        w.Write("WAVE"u8);
        w.Write("fmt "u8);
        w.Write(16);
        w.Write((short)1);   // PCM
        w.Write(channels);
        w.Write(rate);
        w.Write(rate * 2 * channels); // byte rate
        w.Write((short)(2 * channels)); // block align
        w.Write((short)16);  // bits per sample
        w.Write("data"u8);
        w.Write(dataBytes);
        var sample = (short)(level * short.MaxValue);
        for (var i = 0; i < dataBytes / 2; i++) w.Write(sample);
        w.Flush();
        return ms.ToArray();
    }

    public static byte[] Srt() => Encoding.UTF8.GetBytes("1\n00:00:00,500 --> 00:00:02,000\nHello\n\n2\n00:00:02,500 --> 00:00:04,000\nWorld\n");
}
