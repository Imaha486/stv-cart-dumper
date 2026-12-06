namespace StvDumperGUI;

static class Program
{
    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
        string exeDir = AppContext.BaseDirectory;
        string stvCpp = Path.Combine(exeDir, "stv.cpp");
        if (!File.Exists(stvCpp))
        {
            MessageBox.Show(
                "同じフォルダに MAME の stv.cpp が見つかりません。\n\n" +
                "https://github.com/mamedev/mame/blob/master/src/mame/sega/stv.cpp\n" +
                "を「Raw」で表示して stv.cpp という名前で保存し、\n" + exeDir + "\nに置いてから起動してください。",
                "ST-V Cart Dumper GUI", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }
        MameDb db;
        try { db = MameDb.Load(stvCpp); }
        catch (Exception ex)
        {
            MessageBox.Show("stv.cpp の読み込みに失敗しました:\n" + ex.Message, "ST-V Cart Dumper GUI", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }
        if (db.Sets.Count == 0)
        {
            MessageBox.Show("stv.cpp に ROM_START( ... ) の定義が見つかりません。ファイルが正しいか確認してください。", "ST-V Cart Dumper GUI", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }
        Application.Run(new MainForm(db, exeDir));
    }
}
