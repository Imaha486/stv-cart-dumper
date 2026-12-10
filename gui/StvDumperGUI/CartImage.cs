namespace StvDumperGUI;

/// <summary>The 48MB linear cart image (CS0 32MB + CS1 16MB) and extraction helpers.</summary>
public sealed class CartImage
{
    public byte[] Cs0 { get; }
    public byte[] Cs1 { get; }
    public CartImage(byte[] cs0, byte[] cs1) { Cs0 = cs0; Cs1 = cs1; }

    public static CartImage Load(string dir)
    {
        var cs0 = File.ReadAllBytes(Path.Combine(dir, "cs0.bin"));
        var cs1 = File.ReadAllBytes(Path.Combine(dir, "cs1.bin"));
        if (cs0.Length != MameDb.Cs0Size || cs1.Length != MameDb.Cs1Size)
            throw new InvalidDataException("cs0.bin は 32MB、cs1.bin は 16MB である必要があります。");
        return new CartImage(cs0, cs1);
    }

    /// <summary>Read raw bytes from the linear 48MB space (SH-2 byte order).</summary>
    public byte[] ReadRaw(long offset, long length)
    {
        var dst = new byte[length];
        long pos = 0;
        while (pos < length)
        {
            long a = offset + pos;
            byte[] src; long so;
            if (a < MameDb.Cs0Size) { src = Cs0; so = a; }
            else if (a < MameDb.Cs0Size + MameDb.Cs1Size) { src = Cs1; so = a - MameDb.Cs0Size; }
            else { Array.Fill(dst, (byte)0xFF, (int)pos, (int)(length - pos)); break; }
            long n = Math.Min(length - pos, src.Length - so);
            Buffer.BlockCopy(src, (int)so, dst, (int)pos, (int)n);
            pos += n;
        }
        return dst;
    }

    /// <summary>Extract one ROM the way MAME expects the file.</summary>
    public byte[] Extract(long offset, long size, RomMode mode)
    {
        switch (mode)
        {
            case RomMode.WordSwap:
            {
                var raw = ReadRaw(offset, size);
                for (int i = 0; i + 1 < raw.Length; i += 2) (raw[i], raw[i + 1]) = (raw[i + 1], raw[i]);
                return raw;
            }
            case RomMode.Byte:
            {
                // 8-bit ROM on one byte lane: odd offset -> low byte (D7-D0), even -> high byte
                long start = offset & ~1L; int lane = (int)(offset & 1);
                var raw = ReadRaw(start, size * 2);
                var o = new byte[size];
                for (long i = 0; i < size; i++) o[i] = raw[i * 2 + lane];
                return o;
            }
            default:
                return ReadRaw(offset, size);
        }
    }

    /// <summary>315-5838 carts: the last 16 bytes of a ROM are the chip's registers. If the bytes
    /// before them are a repeating 4-byte filler, extend the filler. Returns true if changed.</summary>
    public static bool Fix5838Tail(byte[] data)
    {
        const int W = 16;
        if (data.Length < 128) return false;
        var pat = data.AsSpan(data.Length - W - 4, 4);
        for (int i = data.Length - W - 64; i < data.Length - W; i += 4)
            if (!data.AsSpan(i, 4).SequenceEqual(pat)) return false;
        bool already = true;
        for (int i = data.Length - W; i < data.Length; i += 4)
            if (!data.AsSpan(i, 4).SequenceEqual(pat)) { already = false; break; }
        if (already) return false;
        for (int i = data.Length - W; i < data.Length; i += 4) pat.CopyTo(data.AsSpan(i, 4));
        return true;
    }

    /// <summary>Readable header text at an offset (for telling a bad read from a new revision).</summary>
    public string HeaderText(long offset, int len = 48)
    {
        var b = ReadRaw(offset, len);
        var sb = new System.Text.StringBuilder();
        foreach (var c in b) sb.Append(c >= 32 && c < 127 ? (char)c : '.');
        return sb.ToString();
    }
}

public sealed class RomResult
{
    public RomEntry Entry = null!;
    public uint Crc;
    public bool Match;
    public bool Fixed5838;
    public bool Blank;      // the dumped data is all 0xFF / all 0x00 (no ROM there) - a match of such a file proves nothing
}

public sealed class SetResult
{
    public GameSet Set = null!;
    public List<RomResult> Roms = new();
    public int Matches => Roms.Count(r => r.Match);
    public int Total => Roms.Count;
    public double Ratio => Total == 0 ? 0 : (double)Matches / Total;
    public int RealMatches => Roms.Count(r => r.Match && !r.Blank);   // matches of non-blank files only
    public bool AllMatch => Total > 0 && Matches == Total && RealMatches > 0;
}

public static class Identifier
{
    /// <summary>Score every set in the database against the image; cached per (offset,size,mode,fix).</summary>
    public static List<SetResult> Identify(CartImage img, MameDb db, bool fix5838, IProgress<int>? progress = null, CancellationToken ct = default)
    {
        var cache = new Dictionary<(long, long, RomMode, bool), (uint crc, bool fixedTail, bool blank)>();
        var results = new List<SetResult>();
        int done = 0;
        foreach (var set in db.Sets)
        {
            ct.ThrowIfCancellationRequested();
            var sr = new SetResult { Set = set };
            foreach (var e in set.Roms)
            {
                var key = (e.Offset, e.Size, e.Mode, fix5838);
                if (!cache.TryGetValue(key, out var v))
                {
                    var data = img.Extract(e.Offset, e.Size, e.Mode);
                    bool fx = false;
                    uint crc = Crc32.Compute(data);
                    if (fix5838 && crc != e.Crc)
                    {
                        fx = CartImage.Fix5838Tail(data);
                        if (fx) crc = Crc32.Compute(data);
                    }
                    bool blank = data.Length > 0 && (data.All(x => x == 0xFF) || data.All(x => x == 0x00));
                    v = (crc, fx, blank);
                    cache[key] = v;
                }
                sr.Roms.Add(new RomResult { Entry = e, Crc = v.crc, Match = v.crc == e.Crc, Fixed5838 = v.fixedTail, Blank = v.blank });
            }
            results.Add(sr);
            progress?.Report(++done * 100 / db.Sets.Count);
        }
        // order: complete sets first, then by matches of real (non-blank) files, then by ratio
        results.Sort((a, b) =>
        {
            int c = b.AllMatch.CompareTo(a.AllMatch);
            if (c != 0) return c;
            c = b.RealMatches.CompareTo(a.RealMatches);
            if (c != 0) return c;
            c = b.Matches.CompareTo(a.Matches);
            if (c != 0) return c;
            c = b.Ratio.CompareTo(a.Ratio);
            if (c != 0) return c;
            return string.CompareOrdinal(a.Set.Name, b.Set.Name);
        });
        return results;
    }
}
