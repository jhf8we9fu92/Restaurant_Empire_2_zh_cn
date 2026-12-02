using System.Text;
using Re2L10nTool.Commands;

Console.OutputEncoding = Encoding.UTF8;

if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
{
    PrintUsage();
    return 0;
}

string cmd = args[0].ToLowerInvariant();
string gameDir = RepoPaths.DefaultGameDir;
string? filter = null;
bool deploy = false;
bool onlyChanged = false;
bool rebuildDll = false;

for (int i = 1; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--game-dir" when i + 1 < args.Length:
            gameDir = args[++i];
            break;
        case "--filter" when i + 1 < args.Length:
            filter = args[++i];
            break;
        case "--deploy":
            deploy = true;
            break;
        case "--only-changed":
            onlyChanged = true;
            break;
        case "--rebuild-dll":
            rebuildDll = true;
            break;
        default:
            Console.Error.WriteLine($"Unknown option: {args[i]}");
            PrintUsage();
            return 1;
    }
}

var paths = new RepoPaths();

return cmd switch
{
    "extract" => ExtractCommand.Run(paths, gameDir),
    "validate" => ValidateCommand.Run(paths, null, gameDir),
    "pack" => PackCommand.Run(paths, gameDir, deploy, onlyChanged, rebuildDll),
    "deploy" => PackCommand.RunDeploy(paths, gameDir, rebuildDll),
    "build-dll" => PackCommand.BuildCppDll(paths),
    "restore" => RestoreCommand.Run(gameDir),
    "roundtrip" => RoundTripCommand.Run(gameDir),
    "dds-extract" => DdsCommands.RunExtract(paths, gameDir, filter),
    "dds-render" => DdsCommands.RunRender(paths, gameDir, filter),
    "dds-validate" => DdsCommands.RunValidate(paths, gameDir),
    "dds-pack" => DdsCommands.RunPackOnly(paths, gameDir, deploy),
    _ => UnknownCommand(cmd),
};

static int UnknownCommand(string cmd)
{
    Console.Error.WriteLine($"Unknown command: {cmd}");
    PrintUsage();
    return 1;
}

static void PrintUsage()
{
    Console.WriteLine("""
    Re2L10nTool.Cli - Restaurant Empire 2 简体中文汉化命令行工具

    用法:
      dotnet run --project tools/Re2L10nTool.Cli -- <command> [options]

    文本与部署命令:
      extract       从游戏原版文件提取全部英文文本到 l10n/
      validate      校验 l10n/ 全部译文及贴图覆盖，输出进度表
      pack          将 l10n/ 文本与贴图打包至 tools/dist/
      deploy        执行部署全部文本、补丁与贴图
      build-dll     使用 Visual Studio 的 MSBuild 重新编译 Win32 发布版补丁
      restore       从游戏目录 _zh_cn_backup/ 还原至原版英文并清理补丁文件
      roundtrip     对全部游戏资源格式执行无损测试

    DDS 贴图命令:
      dds-extract   将游戏 int6x4/*.dds 提取为 PNG + BMP_*.BIN 切片 + _guide.png 参考图至 tools/dds_work/
      dds-render    按 l10n/dds/dds_manifest.json 程序化渲染文字切片 PNG
      dds-validate  单独校验 l10n/dds/ 清单与全部覆盖 PNG 的尺寸、格式与越界
      dds-pack      将 l10n/dds/ 打包至 tools/dist/int6x4/

    选项:
      --game-dir <path>   指定游戏根目录
      --filter <names>    (dds-extract / dds-render) 逗号分隔的图集过滤列表，如 mainmenu,Progress,GameOpti
      --deploy            (pack / dds-pack) 打包后直接部署到游戏目录并自动备份原文件
      --only-changed      (pack) 仅输出有改动的资源文件
      --rebuild-dll       (pack / deploy) 同时重新编译补丁
    """);
}
