using System.Buffers.Binary;
using System.Text;

namespace StvDumperGUI;

/// <summary>
/// 315-5838 read-through recovery (SA7 firmware).
/// The chip hides the last 16 bytes of every 8MB bank behind its registers. SA7 reads each bank again
/// THROUGH the chip with a pass-through code table, so the chip returns the ROM word stream with only its
/// word cipher applied - including the 16 hidden bytes. Comparing the rest of the bank (raw vs chip) gives
/// the ROM-word -> chip-word table, which is inverted to recover those 16 bytes.
/// Records (id -> bytes): rb--/ra-- CPU view of bank tails, pN-1 probe, tN-1/uN-1/vN-1 tail reads, cN-1 whole bank.
/// </summary>
public static class Chip5838
{
    public const int Bank = 0x800000;
    public static int RecordSize(string id) => id.Length == 4 && char.IsDigit(id[1]) ? id[0] switch { 'c' => Bank, 'p' => 64, 't' => 256, 'u' => 16, 'v' => 32, _ => 0 } : 0;

    public sealed class Result
    {
        public bool ChipFound;
        public List<int> Banks = new();
        public int TableSize;          // distinct ROM words seen
        public int Conflicts;
        public int Patched;            // banks whose tail was recovered
        public string Report = "";
        public string Summary = "";    // one line for the status label
    }

    /// <summary>Runs the recovery, patches cs0/cs1 in place, writes chip_report.txt and chip/table_rom_to_chip.bin under dir (if given).</summary>
    public static Result Recover(byte[] cs0, byte[] cs1, IReadOnlyDictionary<string, byte[]> chip, IReadOnlyDictionary<string, int> records, string? dir)
    {
        var r = new Result();
        var L = new StringBuilder();
        var probes = chip.Keys.Where(k => k[0] == 'p').OrderBy(k => k).ToList();
        var banks = chip.Keys.Where(k => k[0] == 'c' && char.IsDigit(k[1])).Select(k => k[1] - '0').OrderBy(n => n).ToList();
        L.AppendLine("315-5838 read-through: probes " + string.Join(" ", probes.Select(k => $"{k[..2]}={(chip.ContainsKey("c" + k[1..]) ? "yes" : "no")}")) +
                     ", chip answered on bank(s) " + (banks.Count > 0 ? string.Join(",", banks) : "none"));
        if (banks.Count == 0)
        {
            L.AppendLine("no 315-5838 found (or no answer): image left as received");
            r.Report = L.ToString(); r.Summary = "315-5838: なし";
            Write(dir, r, null); return r;
        }
        r.ChipFound = true; r.Banks = new List<int>(banks);
        var map = new int[65536]; Array.Fill(map, -1);
        var tails = new Dictionary<int, Dictionary<char, ushort[]>>();
        foreach (int n in banks.ToList())
        {
            string cid = $"c{n}-1";
            if (!records.TryGetValue(cid, out int cnt) || cnt < Bank / 0x10000) { L.AppendLine($"bank {n}: chip dump incomplete ({cnt}/{Bank / 0x10000} records), skipped"); continue; }
            var raw = n < 4 ? cs0.AsSpan(n * Bank, Bank) : cs1.AsSpan((n - 4) * Bank, Bank);
            var dec = chip[cid].AsSpan(0, Bank);
            // sanity: a chip-less bank returns a constant value, which is not a decoded ROM stream
            var local = new int[65536]; Array.Fill(local, -1);
            int seen = 0, conf = 0;
            var distinct = new HashSet<int>();
            for (int i = 0; i < 8192; i += 2) distinct.Add((dec[i] << 8) | dec[i + 1]);
            for (int i = 0; i < Bank - 16; i += 2)
            {
                int c = (raw[i] << 8) | raw[i + 1], p = (dec[i] << 8) | dec[i + 1];
                if (local[c] < 0) { local[c] = p; seen++; }
                else if (local[c] != p) conf++;
            }
            if (conf > Bank / 200 || distinct.Count <= 2)
            {
                L.AppendLine($"bank {n}: chip output is not a decoded ROM stream ({seen} distinct ROM words, {conf} conflicting words) -> treated as no chip");
                r.Banks.Remove(n); continue;
            }
            for (int c = 0; c < 65536; c++) if (local[c] >= 0 && map[c] < 0) map[c] = local[c];
            r.Conflicts += conf;
            L.AppendLine($"bank {n}: {seen} new ROM words, {conf} conflicting words");
            var reads = new Dictionary<char, ushort[]>();
            foreach (char k in "utv") if (chip.TryGetValue($"{k}{n}-1", out var b) && b.Length >= 16) reads[k] = Words(b.AsSpan(b.Length - 16, 16));
            reads['c'] = Words(dec.Slice(Bank - 16, 16));
            tails[n] = reads;
        }
        if (tails.Count == 0)
        {
            L.AppendLine("no bank produced a usable chip stream: image left as received");
            r.ChipFound = false; r.Report = L.ToString(); r.Summary = "315-5838: なし（探り読みに応答なし）";
            Write(dir, r, null); return r;
        }
        r.TableSize = map.Count(v => v >= 0);
        var inv = new int[65536]; Array.Fill(inv, -1);
        for (int c = 0; c < 65536; c++) if (map[c] >= 0) inv[map[c]] = inv[map[c]] == -1 ? c : -2;
        L.AppendLine($"mapping table: {r.TableSize} / 65536 values, {inv.Count(v => v >= 0)} chip outputs with a unique ROM word");
        foreach (var (n, reads) in tails)
        {
            L.AppendLine($"bank {n} tail reads: " + string.Join("; ", reads.Select(kv => $"{kv.Key}={Hex(kv.Value)}")));
            if (reads.Values.Select(Hex).Distinct().Count() > 1) L.AppendLine("   WARNING: tail reads disagree, using the direct 16-byte seek");
            var tail = reads.TryGetValue('u', out var u) ? u : reads.TryGetValue('t', out var t) ? t : reads.TryGetValue('v', out var v) ? v : reads['c'];
            var rec = new int[8]; bool ok = true;
            for (int i = 0; i < 8; i++)
            {
                rec[i] = inv[tail[i]];
                if (rec[i] < 0) { ok = false; L.AppendLine($"   chip word {tail[i]:x4}: {(rec[i] == -1 ? "never seen elsewhere, cannot invert" : "ambiguous")}"); }
            }
            var img = n < 4 ? cs0 : cs1; int off = (n < 4 ? n : n - 4) * Bank + Bank - 16;
            L.AppendLine("   register window as read by the CPU: " + Hex(Words(img.AsSpan(off, 16))));
            L.AppendLine("   recovered ROM words              : " + string.Join(" ", rec.Select(c => c < 0 ? "----" : c.ToString("x4"))));
            if (ok)
            {
                for (int i = 0; i < 8; i++) { img[off + i * 2] = (byte)(rec[i] >> 8); img[off + i * 2 + 1] = (byte)rec[i]; }
                r.Patched++; L.AppendLine($"   -> patched into cs{(n < 4 ? 0 : 1)}.bin");
            }
        }
        r.Report = L.ToString();
        r.Summary = $"315-5838: あり（区画 {string.Join(",", r.Banks)}）  対応表 {r.TableSize}/65536  矛盾 {r.Conflicts}  末尾復元 {r.Patched}/{tails.Count} 区画";
        Write(dir, r, map);
        return r;
    }

    static void Write(string? dir, Result r, int[]? map)
    {
        if (dir == null) return;
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "chip_report.txt"), r.Report.Replace("\n", "\r\n").Replace("\r\r", "\r"));
        if (map == null) return;
        var cd = Path.Combine(dir, "chip"); Directory.CreateDirectory(cd);
        var tb = new byte[131072];
        for (int c = 0; c < 65536; c++) BinaryPrimitives.WriteUInt16BigEndian(tb.AsSpan(c * 2), (ushort)(map[c] < 0 ? 0xFFFF : map[c]));
        File.WriteAllBytes(Path.Combine(cd, "table_rom_to_chip.bin"), tb);
    }

    static ushort[] Words(ReadOnlySpan<byte> b) { var w = new ushort[b.Length / 2]; for (int i = 0; i < w.Length; i++) w[i] = (ushort)((b[i * 2] << 8) | b[i * 2 + 1]); return w; }
    static string Hex(ushort[] w) => string.Join(" ", w.Select(x => x.ToString("x4")));
}
