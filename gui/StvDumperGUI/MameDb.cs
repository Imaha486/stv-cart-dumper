using System.Text;
using System.Text.RegularExpressions;

namespace StvDumperGUI;

public enum RomMode { WordSwap, Byte, Raw }

public sealed class RomEntry
{
    public string File = "";
    public long Offset;      // offset in the 48MB linear cart space (CS0 at 0, CS1 at 0x2000000)
    public long Size;        // size of the output file
    public RomMode Mode;
    public uint Crc;
    public override string ToString() => File;
}

public sealed class GameSet
{
    public string Name = "";
    public string Title = "";
    public List<RomEntry> Roms = new();
    public override string ToString() => $"{Name}  {Title}";
}

/// <summary>Parses ROM_START blocks of MAME's src/mame/sega/stv.cpp.</summary>
public sealed class MameDb
{
    public List<GameSet> Sets { get; } = new();
    public const long Cs0Size = 0x2000000;
    public const long Cs1Size = 0x1000000;

    static readonly Regex RxBlock = new(@"ROM_START\(\s*(\w+)\s*\)(.*?)ROM_END", RegexOptions.Singleline | RegexOptions.Compiled);
    static readonly Regex RxCart = new(@"ROM_REGION32_BE\(\s*0x[0-9a-fA-F]+\s*,\s*""cart"".*?(?=ROM_REGION|$)", RegexOptions.Singleline | RegexOptions.Compiled);
    static readonly Regex RxLoad = new(@"(ROM_LOAD16_WORD_SWAP|ROM_LOAD16_BYTE|ROM_LOAD)\(\s*""([^""]+)""\s*,\s*0x([0-9a-fA-F]+)\s*,\s*0x([0-9a-fA-F]+)\s*,\s*CRC\(([0-9a-fA-F]+)\)", RegexOptions.Compiled);
    static readonly Regex RxGame = new(@"GAME\(\s*\d+\s*,\s*(\w+)\s*,[^""]*""[^""]*""\s*,\s*""([^""]*)""", RegexOptions.Compiled);

    public static MameDb Load(string path)
    {
        string src = File.ReadAllText(path, Encoding.UTF8);
        var db = new MameDb();
        var titles = new Dictionary<string, string>();
        foreach (Match g in RxGame.Matches(src)) titles[g.Groups[1].Value] = g.Groups[2].Value;

        foreach (Match m in RxBlock.Matches(src))
        {
            string name = m.Groups[1].Value;
            string body = m.Groups[2].Value;
            var cart = RxCart.Match(body);
            if (!cart.Success) continue;
            var set = new GameSet { Name = name, Title = titles.TryGetValue(name, out var t) ? t : "" };
            foreach (Match l in RxLoad.Matches(cart.Value))
            {
                var e = new RomEntry
                {
                    File = l.Groups[2].Value,
                    Offset = Convert.ToInt64(l.Groups[3].Value, 16),
                    Size = Convert.ToInt64(l.Groups[4].Value, 16),
                    Crc = Convert.ToUInt32(l.Groups[5].Value, 16),
                    Mode = l.Groups[1].Value switch
                    {
                        "ROM_LOAD16_WORD_SWAP" => RomMode.WordSwap,
                        "ROM_LOAD16_BYTE" => RomMode.Byte,
                        _ => RomMode.Raw
                    }
                };
                set.Roms.Add(e);
            }
            if (set.Roms.Count > 0) db.Sets.Add(set);
        }
        return db;
    }
}
