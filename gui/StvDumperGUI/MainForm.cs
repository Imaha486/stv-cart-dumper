using System.Diagnostics;
using System.IO.Compression;
using System.Text;

namespace StvDumperGUI;

public sealed class MainForm : Form
{
    readonly MameDb _db;
    readonly string _exeDir;
    string TempDir => Path.Combine(_exeDir, "temp");
    string OutDir => Path.Combine(_exeDir, "out");

    CartImage? _img;
    List<SetResult>? _results;
    CancellationTokenSource? _cts;

    // --- dump group
    readonly ComboBox cbPort = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 120 };
    readonly Button btnRefresh = new() { Text = "更新", Width = 60 };
    readonly Button btnDump = new() { Text = "吸い出し開始", Width = 120, Height = 30 };
    readonly Button btnStop = new() { Text = "中止", Width = 60, Height = 30, Enabled = false };
    readonly Button btnLoadTemp = new() { Text = "前回の temp を読み込む", Width = 170, Height = 30 };
    readonly ProgressBar pb = new() { Width = 640, Height = 20, Maximum = 768 };
    readonly Label lblStat = new() { AutoSize = true, Text = "待機中" };
    readonly TextBox txtLog = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Width = 640, Height = 90, Font = new Font("Consolas", 9) };

    // --- identify group
    readonly CheckBox chkFix = new() { Text = "315-5838 搭載カートの末尾 16 バイトを埋め草で補完する（チップ経由の復元ができなかったときの保険）", AutoSize = true, Checked = true };
    readonly Button btnIdentify = new() { Text = "ゲームを判別", Width = 120, Height = 30, Enabled = false };
    readonly ListBox lbSets = new() { Width = 640, Height = 110, Font = new Font("Consolas", 9) };
    readonly ListView lvRoms = new() { View = View.Details, FullRowSelect = true, Width = 640, Height = 170, Font = new Font("Consolas", 9) };
    readonly Label lblHeader = new() { AutoSize = true, Font = new Font("Consolas", 9) };
    readonly CheckBox chkZip = new() { Text = "ZIP も作る（エミュレータ用）", AutoSize = true, Checked = true };
    readonly Button btnExport = new() { Text = "この名前で書き出し", Width = 150, Height = 30, Enabled = false };
    readonly Button btnOpenOut = new() { Text = "出力フォルダを開く", Width = 140, Height = 30 };

    // --- custom group
    readonly DataGridView dgv = new() { Width = 640, Height = 150, AllowUserToAddRows = true, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, Font = new Font("Consolas", 9) };
    readonly Button btnCustom = new() { Text = "カスタム分割で書き出し", Width = 170, Height = 30, Enabled = false };
    readonly Button btnFromSet = new() { Text = "選択中セットの定義を表に入れる", Width = 220, Height = 30 };

    public MainForm(MameDb db, string exeDir)
    {
        _db = db; _exeDir = exeDir;
        Text = $"ST-V Cart Dumper GUI  v1.0   (stv.cpp: {db.Sets.Count} セット)";
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Yu Gothic UI", 9.5f);
        ClientSize = new Size(700, 960);
        MinimumSize = new Size(716, 600);
        FormBorderStyle = FormBorderStyle.Sizable; MaximizeBox = true;
        StartPosition = FormStartPosition.CenterScreen;

        var root = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(8, 8, 8, 8), AutoScroll = true };
        root.HorizontalScroll.Maximum = 0; root.HorizontalScroll.Enabled = false; root.HorizontalScroll.Visible = false;
        Controls.Add(root);

        // ---- 1. dump
        var (g1, p1) = Group("1. 吸い出し（RP2040-Zero → temp\\cs0.bin, cs1.bin）");
        p1.Controls.Add(Row(new Label { Text = "COM ポート:", AutoSize = true, Padding = new Padding(0, 6, 0, 0) }, cbPort, btnRefresh, btnDump, btnStop));
        p1.Controls.Add(Row(btnLoadTemp, new Label { Text = "← 前回吸い出した temp\\cs0.bin / cs1.bin をそのまま判別に使う", AutoSize = true, Padding = new Padding(0, 6, 0, 0) }));
        p1.Controls.Add(pb);
        p1.Controls.Add(lblStat);
        p1.Controls.Add(txtLog);
        root.Controls.Add(g1);

        // ---- 2. identify
        var (g2, p2) = Group("2. ゲームの判別と MAME 形式での書き出し（out\\<セット名>\\）");
        p2.Controls.Add(Row(btnIdentify, chkFix));
        p2.Controls.Add(new Label { Text = "一致数の多い順。ROM バージョン違いは一致数で見分けられます：", AutoSize = true });
        p2.Controls.Add(lbSets);
        lvRoms.Columns.Add("ファイル", 150); lvRoms.Columns.Add("サイズ", 70); lvRoms.Columns.Add("CRC32(実測)", 100); lvRoms.Columns.Add("CRC32(MAME)", 100); lvRoms.Columns.Add("結果", 150);
        p2.Controls.Add(lvRoms);
        p2.Controls.Add(lblHeader);
        p2.Controls.Add(Row(btnExport, chkZip, btnOpenOut));
        root.Controls.Add(g2);

        // ---- 3. custom
        var (g3, p3) = Group("3. カスタム分割（玄人向け：任意の範囲を任意のファイル名で切り出す）");
        dgv.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "開始 (hex)", Name = "off" });
        dgv.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "サイズ (hex)", Name = "size" });
        var cm = new DataGridViewComboBoxColumn { HeaderText = "形式", Name = "mode" };
        cm.Items.AddRange("16bit (WORD_SWAP)", "8bit 奇数側 (16_BYTE)", "8bit 偶数側", "そのまま (RAW)");
        dgv.Columns.Add(cm);
        dgv.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "ファイル名", Name = "file" });
        p3.Controls.Add(new Label { Text = "開始は 48MB 空間の 16 進（CS0 = 0x0000000〜0x1FFFFFF、CS1 = 0x2000000〜0x2FFFFFF）\r\n例: 開始 0x0400000 / サイズ 0x400000 / 16bit (WORD_SWAP) / mpr19533.2", AutoSize = true });
        p3.Controls.Add(dgv);
        p3.Controls.Add(Row(btnFromSet, btnCustom));
        root.Controls.Add(g3);

        // events
        btnRefresh.Click += (_, _) => RefreshPorts();
        btnDump.Click += async (_, _) => await DumpAsync();
        btnStop.Click += (_, _) => _cts?.Cancel();
        btnLoadTemp.Click += (_, _) => LoadTemp();
        btnIdentify.Click += async (_, _) => await IdentifyAsync();
        lbSets.SelectedIndexChanged += (_, _) => ShowSet();
        btnExport.Click += (_, _) => Export();
        btnOpenOut.Click += (_, _) => { Directory.CreateDirectory(OutDir); Process.Start(new ProcessStartInfo(OutDir) { UseShellExecute = true }); };
        btnFromSet.Click += (_, _) => FillCustomFromSet();
        btnCustom.Click += (_, _) => ExportCustom();

        RefreshPorts();
        if (File.Exists(Path.Combine(TempDir, "cs0.bin"))) Log("temp フォルダに前回の吸い出し結果があります（「temp の cs0/cs1 を読み込む」で再利用できます）");
    }

    static (GroupBox, FlowLayoutPanel) Group(string title)
    {
        var g = new GroupBox { Text = title, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(10), Margin = new Padding(0, 0, 0, 10) };
        var fl = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Location = new Point(10, 24) };
        g.Controls.Add(fl);
        return (g, fl);
    }
    static FlowLayoutPanel Row(params Control[] cs)
    {
        var f = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = new Padding(0, 2, 0, 2) };
        foreach (var c in cs) { c.Margin = new Padding(0, 0, 8, 0); f.Controls.Add(c); }
        return f;
    }

    void Log(string s)
    {
        txtLog.AppendText($"[{DateTime.Now:HH:mm:ss}] {s}\r\n");
    }

    void RefreshPorts()
    {
        var sel = cbPort.SelectedItem as string;
        cbPort.Items.Clear();
        foreach (var p in Win32Serial.ListPorts()) cbPort.Items.Add(p);
        if (cbPort.Items.Count > 0) cbPort.SelectedIndex = Math.Max(0, sel != null ? cbPort.Items.IndexOf(sel) : cbPort.Items.Count - 1);
    }

    async Task DumpAsync()
    {
        if (cbPort.SelectedItem is not string port) { MessageBox.Show("COM ポートを選んでください。RP2040-Zero を USB でつなぎ、「更新」を押してください。"); return; }
        btnDump.Enabled = false; btnStop.Enabled = true; btnLoadTemp.Enabled = false; btnIdentify.Enabled = false; btnExport.Enabled = false; btnCustom.Enabled = false;
        _img = null; _results = null; lbSets.Items.Clear(); lvRoms.Items.Clear(); lblHeader.Text = "";
        pb.Value = 0;
        _cts = new CancellationTokenSource();
        var rx = new Receiver();
        Log($"{port} で待機中 … ST-V の電源を入れてください（RP2040-Zero の USB は先につないでおく）");
        lblStat.Text = "待機中（ST-V の電源を入れてください）";
        var prog = new Progress<ReceiveStatus>(s =>
        {
            pb.Value = Math.Min(pb.Maximum, s.Blocks);
            double kbs = s.Seconds > 0 ? s.Bytes / s.Seconds / 1024 : 0;
            lblStat.Text = $"{s.Blocks} / {s.Total} ブロック   受信 {s.Bytes / 1024:N0} KB   {kbs:F1} KB/s   bad={s.Bad}   {s.Seconds:F0} 秒"
                + (s.ChipRecords > 0 ? $"   315-5838 経由 {s.ChipRecords} ブロック" : "")
                + (s.Passes > 0 ? $"   {s.Passes} 周目完了" : "")
                + (s.Blocks >= s.Total ? "   （315-5838 の確認中 …）" : "");
            if (!string.IsNullOrWhiteSpace(s.Text)) foreach (var line in s.Text.Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries)) Log("ST-V: " + line.Trim());
            if (!string.IsNullOrWhiteSpace(s.ChipText)) foreach (var line in s.ChipText.Split('\n', StringSplitOptions.RemoveEmptyEntries)) Log(line);
        });
        try
        {
            await Task.Run(() => rx.Run(port, prog, _cts.Token));
            Directory.CreateDirectory(TempDir);
            Chip5838.Result? chipRes = null;
            if (rx.Complete && rx.Chip.Count > 0)
            {
                lblStat.Text = "315-5838 の対応表を作成中 …";
                chipRes = await Task.Run(() => Chip5838.Recover(rx.Cs0, rx.Cs1, rx.Chip, rx.ChipRecords, TempDir));
                foreach (var line in chipRes.Report.Split('\n', StringSplitOptions.RemoveEmptyEntries)) Log(line.TrimEnd());
            }
            rx.Save(TempDir);
            if (rx.Complete)
            {
                Log($"吸い出し完了。temp\\cs0.bin / cs1.bin に保存しました。" + (chipRes != null ? "  " + chipRes.Summary : "  315-5838: なし（通常のカート）"));
                _img = new CartImage(rx.Cs0, rx.Cs1);
                lblStat.Text += "   完了" + (chipRes != null ? "   " + chipRes.Summary : "");
                btnIdentify.Enabled = true; btnCustom.Enabled = true;
                await IdentifyAsync();
            }
            else
            {
                int miss = rx.Missing().Count();
                Log($"中止しました（不足 {miss} ブロック）。temp に途中結果を保存しました。もう一度「吸い出し開始」で続きから埋まります。");
            }
        }
        catch (Exception ex)
        {
            Log("エラー: " + ex.Message);
            MessageBox.Show(ex.Message, "吸い出しエラー", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            btnDump.Enabled = true; btnStop.Enabled = false; btnLoadTemp.Enabled = true;
            _cts.Dispose(); _cts = null;
        }
    }

    void LoadTemp()
    {
        try
        {
            _img = CartImage.Load(TempDir);
            Log("temp\\cs0.bin / cs1.bin を読み込みました。");
            btnIdentify.Enabled = true; btnCustom.Enabled = true;
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "読み込みエラー", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }

    async Task IdentifyAsync()
    {
        if (_img == null) return;
        btnIdentify.Enabled = false; lbSets.Items.Clear(); lvRoms.Items.Clear(); btnExport.Enabled = false;
        lblStat.Text = "判別中 …";
        var img = _img; bool fix = chkFix.Checked;
        var prog = new Progress<int>(p => lblStat.Text = $"判別中 … {p}%");
        _results = await Task.Run(() => Identifier.Identify(img, _db, fix, prog));
        lblStat.Text = "判別完了";
        int shown = 0;
        foreach (var r in _results)
        {
            if (r.RealMatches == 0 && shown >= 5) break;
            string mark = r.AllMatch ? "◎" : r.RealMatches > 0 ? "○" : "　";
            lbSets.Items.Add($"{mark} {r.Matches,2}/{r.Total,-2}  {r.Set.Name,-12} {r.Set.Title}");
            shown++;
        }
        if (_results.Count > 0)
        {
            var best = _results[0];
            lbSets.SelectedIndex = 0;
            if (best.AllMatch) Log($"判別結果: {best.Set.Name} 「{best.Set.Title}」 — 全 {best.Total} ファイル一致（ALL MATCH）");
            else if (best.RealMatches > 0) Log($"判別結果: {best.Set.Name} 「{best.Set.Title}」に最も近い（{best.Matches}/{best.Total} 一致）。不一致 ROM のヘッダ表示を確認してください。");
            else Log("一致する ROM がありません。カートの接触、配線、または MAME 未収録のタイトルの可能性があります。");
        }
        btnIdentify.Enabled = true;
    }

    SetResult? Selected => (_results != null && lbSets.SelectedIndex >= 0 && lbSets.SelectedIndex < _results.Count) ? _results[lbSets.SelectedIndex] : null;

    void ShowSet()
    {
        lvRoms.Items.Clear();
        var r = Selected; if (r == null || _img == null) { btnExport.Enabled = false; return; }
        foreach (var x in r.Roms)
        {
            var it = new ListViewItem(x.Entry.File);
            it.SubItems.Add((x.Entry.Size / 1024) + " KB");
            it.SubItems.Add(x.Crc.ToString("x8"));
            it.SubItems.Add(x.Entry.Crc.ToString("x8"));
            it.SubItems.Add(x.Match ? (x.Fixed5838 ? "OK（末尾 16B 補完）" : x.Blank ? "OK（空領域、判別には使わない）" : "OK") : "NG");
            it.ForeColor = x.Match ? Color.DarkGreen : Color.Firebrick;
            lvRoms.Items.Add(it);
        }
        var first = r.Set.Roms.OrderBy(e => e.Offset).First();
        string hdr = _img.HeaderText(first.Offset);
        lblHeader.Text = $"カートヘッダ (0x{first.Offset:X7}): \"{hdr}\"\r\n" +
                         (hdr.StartsWith("SEGA") ? "→ \"SEGA ST-V\" と読めるのでデータは正常。NG があれば別リビジョン（MAME 未収録）の可能性。"
                                                 : "→ 文字が化けていれば読み取り不良（端子の清掃・再試行・safe 版ファームを試す）。");
        btnExport.Enabled = true;
    }

    void Export()
    {
        var r = Selected; if (r == null || _img == null) return;
        string dir = Path.Combine(OutDir, r.Set.Name);
        Directory.CreateDirectory(dir);
        var written = new List<string>();
        foreach (var x in r.Roms)
        {
            var data = _img.Extract(x.Entry.Offset, x.Entry.Size, x.Entry.Mode);
            if (chkFix.Checked && Crc32.Compute(data) != x.Entry.Crc) CartImage.Fix5838Tail(data);
            string p = Path.Combine(dir, x.Entry.File);
            File.WriteAllBytes(p, data); written.Add(p);
        }
        if (chkZip.Checked)
        {
            string zip = Path.Combine(OutDir, r.Set.Name + ".zip");
            if (File.Exists(zip)) File.Delete(zip);
            using var z = ZipFile.Open(zip, ZipArchiveMode.Create);
            foreach (var p in written) z.CreateEntryFromFile(p, Path.GetFileName(p), CompressionLevel.Optimal);
            Log($"書き出し完了: out\\{r.Set.Name}\\ （{written.Count} ファイル） と out\\{r.Set.Name}.zip");
        }
        else Log($"書き出し完了: out\\{r.Set.Name}\\ （{written.Count} ファイル）");
        if (r.Matches != r.Total) Log($"注意: {r.Total - r.Matches} ファイルは MAME の CRC と一致していません。");
    }

    void FillCustomFromSet()
    {
        var r = Selected; if (r == null) { MessageBox.Show("先に判別してセットを選んでください。"); return; }
        dgv.Rows.Clear();
        foreach (var e in r.Set.Roms)
        {
            string mode = e.Mode switch { RomMode.WordSwap => "16bit (WORD_SWAP)", RomMode.Byte => (e.Offset & 1) == 1 ? "8bit 奇数側 (16_BYTE)" : "8bit 偶数側", _ => "そのまま (RAW)" };
            dgv.Rows.Add("0x" + e.Offset.ToString("X7"), "0x" + e.Size.ToString("X"), mode, e.File);
        }
    }

    void ExportCustom()
    {
        if (_img == null) return;
        string dir = Path.Combine(OutDir, "custom");
        Directory.CreateDirectory(dir);
        int n = 0;
        foreach (DataGridViewRow row in dgv.Rows)
        {
            if (row.IsNewRow) continue;
            string so = (row.Cells["off"].Value ?? "").ToString()!.Trim();
            string ss = (row.Cells["size"].Value ?? "").ToString()!.Trim();
            string sm = (row.Cells["mode"].Value ?? "").ToString()!;
            string sf = (row.Cells["file"].Value ?? "").ToString()!.Trim();
            if (so == "" || ss == "" || sf == "") continue;
            try
            {
                long off = ParseHex(so), size = ParseHex(ss);
                RomMode mode = sm.StartsWith("16bit") ? RomMode.WordSwap : sm.StartsWith("8bit") ? RomMode.Byte : RomMode.Raw;
                if (mode == RomMode.Byte) off = (off & ~1L) | (sm.Contains("奇数") ? 1 : 0);
                var data = _img.Extract(off, size, mode);
                File.WriteAllBytes(Path.Combine(dir, sf), data);
                Log($"custom: {sf}  0x{off:X7} +0x{size:X}  crc32 {Crc32.Compute(data):x8}");
                n++;
            }
            catch (Exception ex) { Log($"custom: {sf} でエラー: {ex.Message}"); }
        }
        Log($"カスタム分割: {n} ファイルを out\\custom\\ に書き出しました。");
    }

    static long ParseHex(string s)
    {
        s = s.Trim().ToLowerInvariant();
        if (s.StartsWith("0x")) s = s[2..];
        if (s.EndsWith("h")) s = s[..^1];
        return Convert.ToInt64(s, 16);
    }
}
