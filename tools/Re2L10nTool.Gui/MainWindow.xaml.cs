using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using Re2L10nTool.Commands;

namespace Re2L10nTool.Gui;

public partial class MainWindow : Window
{
    private readonly RepoPaths? _paths;
    private bool _isBusy;

    public MainWindow()
    {
        InitializeComponent();

        try
        {
            _paths = new RepoPaths();
            RepoRootText.Text = $"仓库路径：{_paths.RepoRoot}";
        }
        catch (Exception ex)
        {
            RepoRootText.Text = $"仓库路径定位失败：{ex.Message}";
            RepoRootText.Foreground = Brushes.Crimson;
        }

        GameDirBox.Text = DetectDefaultGameDir();
        UpdateGameDirStatus();
    }

    private static string DetectDefaultGameDir()
    {
        string[] candidates =
        [
            RepoPaths.DefaultGameDir,
            @"C:\Program Files (x86)\Steam\steamapps\common\Restaurant Empire 2",
            @"D:\SteamLibrary\steamapps\common\Restaurant Empire 2",
            @"E:\SteamLibrary\steamapps\common\Restaurant Empire 2",
            @"F:\SteamLibrary\steamapps\common\Restaurant Empire 2",
            @"G:\SteamLibrary\steamapps\common\Restaurant Empire 2",
        ];

        foreach (string c in candidates)
        {
            if (File.Exists(Path.Combine(c, "re2.exe")))
                return c;
        }
        return RepoPaths.DefaultGameDir;
    }

    private void UpdateGameDirStatus()
    {
        string dir = GameDirBox.Text.Trim();
        bool valid = !string.IsNullOrEmpty(dir) && File.Exists(Path.Combine(dir, "re2.exe"));
        if (valid)
        {
            bool hasBackup = Directory.Exists(Path.Combine(dir, "_zh_cn_backup"));
            GameDirStatusText.Text = hasBackup
                ? "✓ 已检测到 re2.exe（已存在备份）"
                : "✓ 已检测到 re2.exe";
            GameDirStatusText.Foreground = new SolidColorBrush(Color.FromRgb(22, 163, 74));
        }
        else
        {
            GameDirStatusText.Text = "✗ 未在所选目录找到 re2.exe，请点击「浏览...」重新选择";
            GameDirStatusText.Foreground = new SolidColorBrush(Color.FromRgb(220, 38, 38));
        }
    }

    private void GameDirBox_TextChanged(object sender, TextChangedEventArgs e) => UpdateGameDirStatus();

    private void BrowseBtn_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog
        {
            Title = "选择 Restaurant Empire 2 游戏根目录（包含 re2.exe）",
            InitialDirectory = Directory.Exists(GameDirBox.Text) ? GameDirBox.Text : @"E:\",
        };
        if (dlg.ShowDialog(this) == true)
        {
            GameDirBox.Text = dlg.FolderName;
        }
    }

    private void OpenDirectorySafe(string? dir, bool createIfMissing = false)
    {
        if (string.IsNullOrWhiteSpace(dir)) return;
        if (createIfMissing && !Directory.Exists(dir))
            Directory.CreateDirectory(dir);
        if (Directory.Exists(dir))
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });
        else
            MessageBox.Show(this, $"目录不存在：{dir}", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private void OpenGameDirBtn_Click(object sender, RoutedEventArgs e) => OpenDirectorySafe(GameDirBox.Text.Trim());
    private void OpenL10nDirBtn_Click(object sender, RoutedEventArgs e) => OpenDirectorySafe(_paths?.L10nDir);
    private void OpenDdsL10nBtn_Click(object sender, RoutedEventArgs e) => OpenDirectorySafe(_paths?.DdsL10nDir, createIfMissing: true);
    private void OpenDdsWorkBtn_Click(object sender, RoutedEventArgs e) => OpenDirectorySafe(_paths?.DdsWorkDir, createIfMissing: true);

    private void ClearLogBtn_Click(object sender, RoutedEventArgs e) => LogBox.Clear();

    private void AppendLog(string line, bool isError = false)
    {
        Dispatcher.InvokeAsync(() =>
        {
            LogBox.AppendText(isError ? $"[ERR] {line}\r\n" : $"{line}\r\n");
            LogBox.ScrollToEnd();
        });
    }

    private void SetBusy(bool busy, string status)
    {
        _isBusy = busy;
        ActionPanel.IsEnabled = !busy;
        GameDirBox.IsEnabled = !busy;
        BrowseBtn.IsEnabled = !busy;
        BusyBar.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        StatusText.Text = status;
    }

    private async Task RunCommandAsync(string title, bool requireGameDir, Func<RepoPaths, string, IToolLogger, int> action)
    {
        if (_isBusy) return;
        if (_paths is null)
        {
            MessageBox.Show(this, "未找到项目根目录（需包含 patch 和 tools 文件夹）。", "错误",
                MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        string gameDir = GameDirBox.Text.Trim();
        if (requireGameDir && !File.Exists(Path.Combine(gameDir, "re2.exe")))
        {
            MessageBox.Show(this, $"未在所选目录找到 re2.exe：\n{gameDir}", "无效游戏目录",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        SetBusy(true, $"正在执行：{title} ...");
        AppendLog($"\n========== [{DateTime.Now:HH:mm:ss}] {title} ==========");

        var logger = new CallbackToolLogger((msg, err) => AppendLog(msg, err));
        int exitCode = 1;
        try
        {
            exitCode = await Task.Run(() => action(_paths, gameDir, logger));
        }
        catch (Exception ex)
        {
            AppendLog($"异常：{ex.Message}", isError: true);
            exitCode = 1;
        }
        finally
        {
            UpdateGameDirStatus();
            string doneMsg = exitCode == 0 ? $"完成：{title}" : $"失败：{title}（退出码 {exitCode}）";
            SetBusy(false, doneMsg);
        }
    }

    private async void DeployBtn_Click(object sender, RoutedEventArgs e)
    {
        bool rebuild = RebuildDllCheck.IsChecked == true;
        bool onlyChanged = OnlyChangedCheck.IsChecked == true;
        await RunCommandAsync("部署汉化", requireGameDir: true,
            (paths, dir, log) => PackCommand.RunDeploy(paths, dir, rebuild, onlyChanged, log));
    }

    private async void ValidateBtn_Click(object sender, RoutedEventArgs e)
    {
        await RunCommandAsync("校验译文与贴图", requireGameDir: false,
            (paths, dir, log) => ValidateCommand.Run(paths, log, dir));
    }

    private async void ExtractBtn_Click(object sender, RoutedEventArgs e)
    {
        await RunCommandAsync("提取原版文本", requireGameDir: true,
            (paths, dir, log) => ExtractCommand.Run(paths, dir, log));
    }

    private async void PackBtn_Click(object sender, RoutedEventArgs e)
    {
        bool rebuild = RebuildDllCheck.IsChecked == true;
        bool onlyChanged = OnlyChangedCheck.IsChecked == true;
        await RunCommandAsync("仅打包至 dist", requireGameDir: true,
            (paths, dir, log) => PackCommand.Run(paths, dir, deploy: false, onlyChanged: onlyChanged, rebuildDll: rebuild, log: log));
    }

    private async void BuildDllBtn_Click(object sender, RoutedEventArgs e)
    {
        await RunCommandAsync("编译补丁", requireGameDir: false,
            (paths, _, log) => PackCommand.BuildCppDll(paths, log));
    }

    private async void RoundTripBtn_Click(object sender, RoutedEventArgs e)
    {
        await RunCommandAsync("无损测试", requireGameDir: true,
            (_, dir, log) => RoundTripCommand.Run(dir, log));
    }

    private async void RestoreBtn_Click(object sender, RoutedEventArgs e)
    {
        string gameDir = GameDirBox.Text.Trim();
        var confirm = MessageBox.Show(
            this,
            $"确认将以下游戏目录还原至原版英文并移除汉化补丁文件吗？\n\n{gameDir}",
            "确认还原",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes) return;

        await RunCommandAsync("还原英文", requireGameDir: true,
            (_, dir, log) => RestoreCommand.Run(dir, log));
    }

    private async void DdsExtractBtn_Click(object sender, RoutedEventArgs e)
    {
        string filter = DdsFilterBox.Text.Trim();
        await RunCommandAsync("提取 UI 贴图", requireGameDir: true,
            (paths, dir, log) => DdsCommands.RunExtract(paths, dir, string.IsNullOrEmpty(filter) ? null : filter, log));
    }

    private async void DdsRenderBtn_Click(object sender, RoutedEventArgs e)
    {
        string filter = DdsFilterBox.Text.Trim();
        await RunCommandAsync("生成文字贴图", requireGameDir: true,
            (paths, dir, log) => DdsCommands.RunRender(paths, dir, string.IsNullOrEmpty(filter) ? null : filter, log));
    }

    private async void DdsPackBtn_Click(object sender, RoutedEventArgs e)
    {
        await RunCommandAsync("部署 UI 贴图", requireGameDir: true,
            (paths, dir, log) => DdsCommands.RunPackOnly(paths, dir, deploy: true, log));
    }
}
