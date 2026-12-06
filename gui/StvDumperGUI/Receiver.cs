using System.Buffers.Binary;

namespace StvDumperGUI;

public sealed class ReceiveStatus
{
    public int Blocks;          // good blocks so far (max 768)
    public int Total = 768;
    public int Bad;
    public long Bytes;
    public int Passes;
    public double Seconds;
    public string? Text;        // printable text seen outside blocks (banner)
}

/// <summary>
/// Receives the dump stream from the RP2040 bridge:
///   'STVD' addr(4,BE) len(4,BE) data[len] sum32   (64KB blocks, addr = 0x22000000.. / 0x24000000..)
///   'STVE'                                         end of one pass; the board repeats forever.
/// Bad blocks are dropped and filled by a later pass.
/// </summary>
public sealed class Receiver
{
    const uint Cs0Base = 0x22000000, Cs1Base = 0x24000000;
    const int Block = 0x10000;

    public byte[] Cs0 { get; } = new byte[MameDb.Cs0Size];
    public byte[] Cs1 { get; } = new byte[MameDb.Cs1Size];
    readonly HashSet<uint> _have = new();
    public int TotalBlocks => (int)((MameDb.Cs0Size + MameDb.Cs1Size) / Block);
    public bool Complete => _have.Count >= TotalBlocks;
    public IEnumerable<uint> Missing()
    {
        for (uint a = Cs0Base; a < Cs0Base + MameDb.Cs0Size; a += Block) if (!_have.Contains(a)) yield return a;
        for (uint a = Cs1Base; a < Cs1Base + MameDb.Cs1Size; a += Block) if (!_have.Contains(a)) yield return a;
    }

    public Receiver()
    {
        Array.Fill(Cs0, (byte)0xFF);
        Array.Fill(Cs1, (byte)0xFF);
    }

    bool InRange(uint a) => (a >= Cs0Base && a < Cs0Base + MameDb.Cs0Size) || (a >= Cs1Base && a < Cs1Base + MameDb.Cs1Size);

    bool Put(uint addr, ReadOnlySpan<byte> data)
    {
        if (addr >= Cs0Base && addr + (uint)data.Length <= Cs0Base + MameDb.Cs0Size)
            data.CopyTo(Cs0.AsSpan((int)(addr - Cs0Base)));
        else if (addr >= Cs1Base && addr + (uint)data.Length <= Cs1Base + MameDb.Cs1Size)
            data.CopyTo(Cs1.AsSpan((int)(addr - Cs1Base)));
        else return false;
        _have.Add(addr);
        return true;
    }

    public void Save(string dir)
    {
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, "cs0.bin"), Cs0);
        File.WriteAllBytes(Path.Combine(dir, "cs1.bin"), Cs1);
        var miss = Missing().ToList();
        File.WriteAllText(Path.Combine(dir, "status.txt"),
            $"blocks ok: {_have.Count} / {TotalBlocks}\r\n" +
            (miss.Count > 0 ? "missing: " + string.Join(" ", miss.Select(a => a.ToString("X8"))) + "\r\n" : ""));
    }

    /// <summary>Blocking receive loop. Runs until complete or cancelled. Reports status periodically.</summary>
    public void Run(string portName, IProgress<ReceiveStatus> progress, CancellationToken ct)
    {
        using var port = new Win32Serial(portName);
        RunWith(port.Read, progress, ct);
    }

    /// <summary>Same loop with any reader (used by tests). reader returns 0 on timeout.</summary>
    public void RunWith(Func<byte[], int, int, int> read, IProgress<ReceiveStatus> progress, CancellationToken ct)
    {
        var buf = new List<byte>(1 << 20);
        var chunk = new byte[1 << 16];
        var st = new ReceiveStatus { Total = TotalBlocks };
        var t0 = DateTime.UtcNow;
        var lastReport = DateTime.MinValue;
        var text = new System.Text.StringBuilder();

        while (!ct.IsCancellationRequested && !Complete)
        {
            int n = read(chunk, 0, chunk.Length);
            if (n > 0) { buf.AddRange(new ArraySegment<byte>(chunk, 0, n)); st.Bytes += n; }

            // parse as many complete items as possible
            while (true)
            {
                int i = IndexOf(buf, (byte)'S', (byte)'T', (byte)'V');
                if (i < 0)
                {
                    if (buf.Count > 2) { TakeText(buf, buf.Count - 2, text); buf.RemoveRange(0, buf.Count - 2); }
                    break;
                }
                if (i > 0) { TakeText(buf, i, text); buf.RemoveRange(0, i); }
                if (buf.Count < 4) break;
                byte tag = buf[3];
                if (tag == (byte)'E') { st.Passes++; buf.RemoveRange(0, 4); continue; }
                if (tag != (byte)'D') { buf.RemoveRange(0, 3); continue; }
                if (buf.Count < 12) break;
                var hdr = new byte[8]; buf.CopyTo(4, hdr, 0, 8);
                uint addr = BinaryPrimitives.ReadUInt32BigEndian(hdr);
                uint len = BinaryPrimitives.ReadUInt32BigEndian(hdr.AsSpan(4));
                if (len == 0 || len > 0x100000 || (len & 1) != 0) { buf.RemoveRange(0, 3); continue; }
                if (buf.Count < 16 + (int)len) break;
                var data = new byte[len]; buf.CopyTo(12, data, 0, (int)len);
                var sumb = new byte[4]; buf.CopyTo(12 + (int)len, sumb, 0, 4);
                uint sumRx = BinaryPrimitives.ReadUInt32BigEndian(sumb);
                uint sum = 0;
                for (int k = 0; k + 1 < data.Length; k += 2) sum += (uint)((data[k] << 8) | data[k + 1]);
                if (sum == sumRx && Put(addr, data)) buf.RemoveRange(0, 16 + (int)len);
                else { if (InRange(addr)) st.Bad++; buf.RemoveRange(0, 3); }
            }

            var now = DateTime.UtcNow;
            if ((now - lastReport).TotalMilliseconds > 250 || Complete)
            {
                st.Blocks = _have.Count;
                st.Seconds = (now - t0).TotalSeconds;
                if (text.Length > 0) { st.Text = text.ToString(); text.Clear(); } else st.Text = null;
                progress.Report(new ReceiveStatus { Blocks = st.Blocks, Total = st.Total, Bad = st.Bad, Bytes = st.Bytes, Passes = st.Passes, Seconds = st.Seconds, Text = st.Text });
                lastReport = now;
            }
        }
    }

    static int IndexOf(List<byte> b, byte a0, byte a1, byte a2)
    {
        int n = b.Count - 2;
        for (int i = 0; i < n; i++) if (b[i] == a0 && b[i + 1] == a1 && b[i + 2] == a2) return i;
        return -1;
    }

    static void TakeText(List<byte> b, int count, System.Text.StringBuilder sb)
    {
        bool printable = true;
        for (int i = 0; i < count; i++) { byte c = b[i]; if (!((c >= 32 && c < 127) || c == 10 || c == 13)) { printable = false; break; } }
        if (!printable) return;
        for (int i = 0; i < count; i++) sb.Append((char)b[i]);
    }
}
