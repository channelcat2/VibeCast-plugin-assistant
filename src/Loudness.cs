using System.IO;
using System.Text;

namespace VibeCast.Assist;

/// <summary>Brings speech to the level of people talking in a film, whatever voice it comes from.</summary>
internal static class Loudness
{
    /// <summary>How loud the parts are in which something is said, in dB below the loudest there is.</summary>
    public static double Of(Sound s)
    {
        var step = Math.Max(1, s.Rate / 20);
        var parts = new List<double>();
        for (var i = 0; i < s.Samples.Length; i += step)
        {
            double sum = 0;
            var end = Math.Min(s.Samples.Length, i + step);
            for (var j = i; j < end; j++) sum += s.Samples[j] * (double)s.Samples[j];
            parts.Add(sum / (end - i));
        }
        if (parts.Count == 0 || parts.Max() is var most && most < 1e-8) return double.NegativeInfinity;
        return 10 * Math.Log10(parts.Where(p => p > most / 100).Average()); // Pauses don't count.
    }

    /// <summary>The same speech at a level, as a WAV file.</summary>
    public static byte[] Wave(Sound s, double level)
    {
        var now = Of(s);
        var gain = double.IsInfinity(now) ? 0 : Math.Pow(10, Math.Min(level - now, 12) / 20);
        var peak = s.Samples.Length == 0 ? 0 : s.Samples.Max(Math.Abs) * gain;
        if (peak > 0.89) gain *= 0.89 / peak;
        using var all = new MemoryStream();
        using var w = new BinaryWriter(all);
        var size = s.Samples.Length * 2;
        w.Write("RIFF"u8); w.Write(36 + size); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1);
        w.Write(s.Rate); w.Write(s.Rate * 2); w.Write((short)2); w.Write((short)16); w.Write("data"u8); w.Write(size);
        foreach (var x in s.Samples) w.Write((short)Math.Clamp(x * gain * 32767, -32768, 32767));
        w.Flush();
        return all.ToArray();
    }

    /// <summary>Reads what the voices of Windows make: one channel of 16 bits.</summary>
    public static Sound? Read(byte[] wave)
    {
        if (wave.Length < 44 || Encoding.ASCII.GetString(wave, 0, 4) != "RIFF") return null;
        var rate = 0;
        for (var at = 12; at + 8 <= wave.Length;)
        {
            var (name, size) = (Encoding.ASCII.GetString(wave, at, 4), BitConverter.ToInt32(wave, at + 4));
            at += 8;
            if (size < 0) return null;
            if (name == "fmt ")
            {
                if (at + 16 > wave.Length || BitConverter.ToInt16(wave, at + 2) != 1 || BitConverter.ToInt16(wave, at + 14) != 16) return null;
                rate = BitConverter.ToInt32(wave, at + 4);
            }
            else if (name == "data")
            {
                if (rate == 0) return null;
                var s = new float[Math.Min(size, wave.Length - at) / 2];
                for (var i = 0; i < s.Length; i++) s[i] = BitConverter.ToInt16(wave, at + i * 2) / 32768f;
                return new(s, rate);
            }
            at += size + (size & 1);
        }
        return null;
    }
}
