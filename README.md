# Restaurant Empire 2 简体中文汉化工程

面向 Steam 平台 《Restaurant Empire 2》 的简体中文汉化项目。

本项目通过 `dinput8.dll` 代理补丁实现 DBCS（GBK 936）解析、动态中文字库光栅化与中文排版，并配套工具链完成游戏文本和 UI 贴图的提取、校验、打包与部署。

## 下载说明
前往仓库的 Releases 中下载 Restaurant-Empire-2-zh-cn.zip，将压缩包内的全部内容解压到游戏根目录并覆盖即可。

## 目录结构

```text
.
├── l10n/          # 全游戏汉化文本（JSON）及增量 UI 贴图切片（l10n/dds/）
├── patch/         # 代理补丁工程（dinput8.dll）与运行时配置文件
│   ├── src/       # 代理转发、字体渲染 Hook 与 CJK 排版源码
│   └── assets/    # CODEPAGE.RES（GBK 936）与 re2_zh_cn.ini
└── tools/         # .NET 10 自动化工具链
    ├── Re2L10nTool.Core/  # 资源编解码与命令实现
    ├── Re2L10nTool.Cli/   # 命令行工具
    └── Re2L10nTool.Gui/   # WPF 图形界面工具箱
```

## 环境要求

- **操作系统**：Windows 10 / 11
- **工具链**：[.NET 10 SDK](https://dotnet.microsoft.com/)（用于编译和运行 `tools/` 下的 CLI 与 GUI）
- **补丁编译**：Visual Studio 或 Build Tools，需安装 **“使用 C++ 的桌面开发”** 工作负载（包含 MSVC x86/x64 工具集与 Windows 10 SDK）

## 编译说明

### 1. 编译 C++ 代理补丁（`dinput8.dll`）

可通过以下任一方式编译 Win32 发布版补丁，产物默认输出至 `patch/build/dinput8.dll`：

- **命令行**（自动通过 `vswhere` 查找 MSBuild）：
  ```powershell
  dotnet run --project tools/Re2L10nTool.Cli -- build-dll
  ```
- **Visual Studio**：打开 `patch/dinput8.sln`，选择 `Release | Win32` 并生成（`Debug | Win32` 输出至 `patch/build/Debug/dinput8.dll`）。
- **GUI 工具箱**：在界面中直接点击 **编译补丁**。

> 执行 `deploy` 时，若尚未编译 `patch/build/dinput8.dll`，工具也会自动触发编译。

### 2. 编译汉化工具链（CLI / GUI）

在仓库根目录执行：

```powershell
dotnet build tools/Re2L10nTool.sln -c Release
```

也可以直接用 Visual Studio 打开 `tools/Re2L10nTool.sln` 编译或调试运行。

## 使用方法

### 方式一：使用图形工具（推荐）

启动图形界面：

```powershell
dotnet run --project tools/Re2L10nTool.Gui
```

或在编译后直接双击运行 `Re2L10nTool.Gui.exe`。

1. 点击 **浏览...** 选择本地《Restaurant Empire 2》游戏根目录（包含 `re2.exe` 的目录）。
2. 点击 **部署汉化**：工具会自动完成译文与贴图校验、打包、备份原版文件并部署到游戏目录。
3. 如需切换回原版英文，点击 **还原英文** 即可从备份恢复并清理补丁文件。

界面中同时提供 **校验译文与贴图**、**提取原版文本**、**仅打包至 dist**、**编译补丁**、**无损测试** 以及 **贴图提取 / 生成 / 部署** 功能。

### 方式二：使用命令行工具（CLI）

在仓库根目录执行（请将 `<游戏目录>` 替换为本机实际路径）：

```powershell
# 一键校验、打包并部署到游戏目录（自动备份原版文件）
dotnet run --project tools/Re2L10nTool.Cli -- deploy --game-dir "<游戏目录>"

# 部署时同时强制重新编译 dinput8.dll
dotnet run --project tools/Re2L10nTool.Cli -- deploy --rebuild-dll --game-dir "<游戏目录>"

# 还原游戏目录至原版英文并移除补丁文件
dotnet run --project tools/Re2L10nTool.Cli -- restore --game-dir "<游戏目录>"
```

#### 常用命令一览

| 命令 | 说明 |
| --- | --- |
| `deploy` | 校验并打包全部文本、贴图与补丁文件，部署至游戏目录 |
| `validate` | 校验 `l10n/` 下全部文本（GBK 编码、长度、占位符等）及贴图覆盖，输出进度表 |
| `pack` | 将汉化资源打包输出至 `tools/dist/`（支持 `--only-changed`、`--deploy`、`--rebuild-dll`） |
| `extract` | 从原版游戏文件提取英文文本到 `l10n/`（保留已有译文） |
| `build-dll` | 调用 MSBuild 编译 `Release\|Win32` 版 `dinput8.dll` |
| `restore` | 从 `<游戏目录>/_zh_cn_backup/` 还原原版英文并清理补丁文件 |
| `roundtrip` | 对游戏各类资源格式执行位级无损往返测试 |
| `dds-extract` | 将游戏 `int6x4/*.dds` 提取为 PNG、切片与参考图至 `tools/dds_work/` |
| `dds-render` | 按 `l10n/dds/dds_manifest.json` 程序化生成中文文字切片 PNG |
| `dds-validate` | 校验 `l10n/dds/` 清单与覆盖切片的尺寸、格式和越界情况 |
| `dds-pack` | 将 `l10n/dds/` 打包至 `tools/dist/int6x4/`（加 `--deploy` 可直接部署） |

> `dds-extract` 与 `dds-render` 支持 `--filter <names>` 参数，按逗号分隔指定图集名（如 `--filter mainmenu,Progress`）。

### 备份与还原机制

首次部署时，工具会自动将原版被替换的资源文件备份至 `<游戏目录>/_zh_cn_backup/`，后续重复部署不会覆盖已有备份。运行 `restore` 或在 GUI 点击 **还原英文** 即可恢复原版并清除安装的文件。

## 运行时配置（`re2_zh_cn.ini`）

部署完成后，游戏根目录会生成 `re2_zh_cn.ini`，可按需调整中文显示效果（如果玩坏了不负责）：

```ini
[Font]
; 系统中已安装的字体名称（如 Microsoft YaHei、SimHei、SimSun）
FaceName=Microsoft YaHei
; 字体缩放倍率（0.5 - 2.0）
SizeScale=1.0
; CJK 字形最小逻辑像素大小
MinLogicalPx=11
; 垂直基线微调（负数上移，正数下移）
YOffsetAdj=0
; 设为 1 强制为全部 CJK 文本添加黑色描边
ForceOutline=0
; 设为 1 启用 CJK 自动换行、高亮宽度修正与标点避头尾
CjkWordWrap=1

[Debug]
; 设为 1 在游戏目录输出 re2_zh_cn.log 调试日志
EnableLog=1
```

## 开源协议

本项目基于 [MIT License](LICENSE) 开源。
