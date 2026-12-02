namespace Re2L10nTool.Commands;

public sealed class RepoPaths
{
    public const string DefaultGameDir = @"E:\SteamLibrary\steamapps\common\Restaurant Empire 2"; // 我本机的路径，请按需修改。

    public string RepoRoot { get; }
    public string PatchDir   => Path.Combine(RepoRoot, "patch");
    public string PatchDll   => Path.Combine(PatchDir, "build", "dinput8.dll");
    public string ToolsDir   => Path.Combine(RepoRoot, "tools");
    public string L10nDir    => Path.Combine(RepoRoot, "l10n");
    public string DdsL10nDir => Path.Combine(L10nDir, "dds");
    public string DistDir    => Path.Combine(ToolsDir, "dist");
    public string DdsWorkDir => Path.Combine(ToolsDir, "dds_work");

    public RepoPaths(string? explicitRepoRoot = null)
    {
        RepoRoot = explicitRepoRoot ?? FindRepoRoot();
    }

    private static string FindRepoRoot()
    {
        foreach (string start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            var dir = new DirectoryInfo(start);
            while (dir is not null)
            {
                if (Directory.Exists(Path.Combine(dir.FullName, "patch")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "tools")))
                {
                    return dir.FullName;
                }
                dir = dir.Parent;
            }
        }
        throw new DirectoryNotFoundException("未能找到包含“patch”与“tools”文件夹的仓库根目录。");
    }

    /// <summary>
    /// Reads the untouched stock English file, preferring _zh_cn_backup/ then *.orig.bak then live file.
    /// </summary>
    public static byte[] ReadStockFile(string gameDir, string relPath)
    {
        string normalized = relPath.Replace('/', Path.DirectorySeparatorChar);
        string backupPath = Path.Combine(gameDir, "_zh_cn_backup", normalized);
        if (File.Exists(backupPath)) return File.ReadAllBytes(backupPath);

        string fullPath = Path.Combine(gameDir, normalized);
        string bakPath = fullPath + ".orig.bak";
        if (File.Exists(bakPath)) return File.ReadAllBytes(bakPath);

        return File.ReadAllBytes(fullPath);
    }
}
