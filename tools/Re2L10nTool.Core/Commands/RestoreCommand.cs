namespace Re2L10nTool.Commands;

public static class RestoreCommand
{
    public static int Run(string gameDir, IToolLogger? log = null)
    {
        log ??= ConsoleToolLogger.Instance;
        string backupRoot = Path.Combine(gameDir, "_zh_cn_backup");
        if (Directory.Exists(backupRoot))
        {
            foreach (string file in Directory.GetFiles(backupRoot, "*", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(backupRoot, file);
                string dst = Path.Combine(gameDir, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
                File.Copy(file, dst, overwrite: true);
                log.Info($"[Restore] Restored {rel}");
            }
        }

        string[] addedFiles =
        [
            "dinput8.dll",
            "re2_zh_cn.ini",
            "re2_zh_cn.log",
            @"resource\CODEPAGE.RES",
            "GENBIN.SYS",
            "REGENBIN.SYS",
        ];

        foreach (string rel in addedFiles)
        {
            string p = Path.Combine(gameDir, rel);
            if (File.Exists(p))
            {
                File.Delete(p);
                log.Info($"[Restore] Removed {rel}");
            }
        }

        log.Info("[Restore] Game directory restored to stock English state.");
        return 0;
    }
}
