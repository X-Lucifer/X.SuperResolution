# X.SuperResolution

在本地完成图片放大、降噪与细节增强的桌面工具。基于 Avalonia 和 NCNN-Vulkan，提供 Waifu2x、Real-ESRGAN、SRMD 三种引擎，图片处理无需联网。

[下载发行版](https://github.com/X-Lucifer/X.SuperResolution/releases) · [模型目录说明](FOLDER_STRUCTURE.md) · [安装包构建说明](installer/README.md)

## 运行预览

以下预览展示石墨绿配色在亮色和暗色下的图片工作区。

**石墨绿 · 亮色**

![X.SuperResolution 亮色主题：图片工作区与增强设置](docs/screenshots/workspace-light.png)

**石墨绿 · 暗色**

![X.SuperResolution 暗色主题：算法选择、画质设置与任务操作](docs/screenshots/workspace-dark.png)

## 功能

- **三种增强引擎**：切换 Waifu2x、Real-ESRGAN、SRMD，并选择对应模型、倍率和降噪参数。
- **批量任务队列**：一次添加多张图片，通过缩略图识别原图，逐项查看进度、状态与耗时。“全选”复选框可勾选或取消整队，“反选”逐项翻转选择。开始、停止、移除和重新开始均按勾选范围操作。同时运行 1–4 条任务，默认 1 条。
- **输出可配置**：在系统设置里选择 PNG、JPG 或 WEBP，设置保存目录和文件名后缀。点击目录路径可打开文件夹。
- **性能参数**：选择 GPU 设备、分块大小、线程配置及 TTA。
- **运行记录**：查看批次耗时、处理日志和设备信息；批次结束时记录完成情况与本批次实际使用的完整输出目录。
- **界面响应**：任务列表按可视范围创建行，后台导入文件及准备引擎，合并日志与进度通知，降低大批量任务对界面的影响。
- **桌面体验**：石墨绿、克莱因蓝、竞速红、青柠绿和电光紫各有亮暗两款。左下角的系统设置分为通用、界面和关于。界面页可切换配色、语言和本机字体；顶栏支持快捷切换中英文及同组亮暗外观。关于页包含功能说明、版本和 GitHub 项目链接。
- **系统托盘**：托盘菜单可打开主界面或退出应用。启用“关闭窗口时最小化到托盘”后，关闭窗口会保留正在运行的批次。

## 系统与运行环境

当前仓库面向 **Windows 10 / 11 x64** 提供发布脚本，使用 **.NET 10**。目标电脑需要支持 Vulkan 的 GPU 及相应的 x64 显卡驱动。

GitHub Release 的两款绿色版和 NSIS 安装包均使用 NativeAOT，目标电脑无需安装 .NET。主程序随附 NCNN、OpenMP 和图形库 DLL。Full 绿色版与安装包包含全部内置模型。Thin 绿色版适合已有模型的用户，解压后将所需引擎的模型目录放到 `X.SuperResolution.exe` 旁即可处理图片。

## 快速开始

1. 从 [Releases](https://github.com/X-Lucifer/X.SuperResolution/releases) 下载适合的发行包，安装或解压到有写入权限的目录。
2. 启动 `X.SuperResolution.exe`，点击 **添加图片**。支持 PNG、JPG、JPEG、WEBP，单张上限为 50 MB。
3. 在 **增强设置** 中选择引擎、模型、放大倍率和降噪参数。Waifu2x 的 CUNet 可用 1× 仅降噪，两套 UpConv 模型从 2× 起步，最高可选 32×。Real-ESRGAN 的 animevideov3 支持 2×、3× 和 4×，x4plus 系列使用原生 4×，保留完整画面。
4. 在 **系统设置 → 通用** 选择输出格式、目录与文件名后缀。首次启动使用 PNG 和 `_out`，保存在程序目录下的 `output` 文件夹。
5. 勾选要处理的图片，点击 **开始增强**。程序只处理勾选的未完成任务。运行中仍可修改勾选范围，点击 **停止任务** 会取消勾选的运行项，并跳过勾选的等待项。其余任务继续处理。
6. 要比较不同参数的效果，调整 **增强设置**，点击已完成任务右上角的重跑图标，或勾选多条任务后点击队列顶部的 **重新开始**。每次重跑都从完整原图开始，使用点击时的参数。若其他任务仍在处理，单项重跑会排在当前批次之后。

队列中的正方形缩略图按原图比例居中裁切。点击 **移除任务** 可将勾选的项目移出列表，原图和已有输出会保留。正在处理的项目需先停止或等待完成才能移除。

默认保留已有的同名文件，新结果会追加 `_2`、`_3` 等编号。在 **系统设置 → 通用** 打开 **覆盖同名输出文件** 后，新结果成功写入时才会替换已有输出。队列中的原图以及同一批次不同任务的输出始终使用独立路径。

系统设置自动保存到程序目录下的 `settings.json`，包括主题、界面字体、语言、输出目录、格式、后缀、默认引擎、GPU、线程配置、并发数和关闭行为。下次启动时，工作区会打开选定的 Waifu2x、Real-ESRGAN 或 SRMD 引擎。已有配置会沿用亮暗主题、语言和输出目录，原默认模型会转换为其所属引擎。具体模型在工作区选择，每个批次使用点击开始时的参数。

使用可选的 `realesrnet-x4plus` 时，将同名的 `.param` 和 `.bin` 文件放入 `models` 目录。重启后即可在工作区的 Real-ESRGAN 模型列表中选择它。

## 模型与目录

模型文件夹应与主程序放在同一目录，保持原有名称及内部结构。完整包的主要目录如下：

```text
X.SuperResolution/
├── X.SuperResolution.exe
├── vcomp140.dll
├── models/                              # Real-ESRGAN
├── models-cunet/                         # Waifu2x CUNet
├── models-srmd/                          # SRMD
├── models-upconv_7_anime_style_art_rgb/   # Waifu2x 动漫模型
├── models-upconv_7_photo/                # Waifu2x 照片模型
├── output/                              # 默认输出目录，运行时创建
└── settings.json                        # 设置保存后创建
```

各模型的文件组成见 [FOLDER_STRUCTURE.md](FOLDER_STRUCTURE.md)。精简包需要补齐所使用引擎的模型；不要将 `.param` 与 `.bin` 文件拆开或改名。

## 从源码运行

准备 .NET 10 SDK。原生引擎还需要 Vulkan 驱动及 x64 `vcomp140.dll`；可通过 Visual Studio 的“使用 C++ 的桌面开发”工作负载取得 OpenMP 运行库。

在仓库根目录执行：

```powershell
dotnet restore X.SuperResolution.slnx
dotnet build X.SuperResolution.slnx
```

将 OpenMP 运行库复制到调试输出目录，再启动程序：

```powershell
$vcompPath = & .\scripts\Resolve-Vcomp140.ps1
Copy-Item -LiteralPath $vcompPath -Destination .\X.SuperResolution\bin\Debug\vcomp140.dll
dotnet run --project .\X.SuperResolution\X.SuperResolution.csproj --no-build
```

模型和原生引擎文件由项目配置复制到构建输出目录。

## 构建发布包

GitHub Actions 只在推送新建的 `v主版本.次版本.修订号` 标签时启动 Windows x64 发布构建。[Directory.Build.props](Directory.Build.props) 的 `<Version>` 是版本来源。标签须与该提交的版本完全一致，各段使用无前导零的十进制整数。应用关于页显示带 `v` 的三段版本，应用和安装包的 Windows 产品版本使用三段，文件版本末尾补 `.0`。

例如，待发布的提交已合入并检出，且 `<Version>` 为 `1.1.0` 时，在该提交上执行以下命令：

```bash
git tag -a v1.1.0 -m "Release v1.1.0"
git push origin refs/tags/v1.1.0
```

工作流从标签对应的源码编译一次 NativeAOT，生成下列三个包和各自的 `.sha256` 校验文件，通过校验后发布到 GitHub Releases。[发布工作流](.github/workflows/release-windows.yml)

| 发行文件（以 1.1.0 为例） | 内容 |
| --- | --- |
| `X.SuperResolution-Portable-Thin-1.1.0-win-x64.7z` | 主程序和运行库，模型由用户提供 |
| `X.SuperResolution-Portable-Full-1.1.0-win-x64.7z` | 主程序、运行库和全部内置模型 |
| `X.SuperResolution-Setup-1.1.0-win-x64.exe` | NSIS 安装包，始终包含全部内置模型 |

本地可使用相同的打包入口。准备 .NET 10 SDK、7-Zip、NSIS 3 Unicode、MSVC C++ 桌面开发工具和 Windows SDK，在仓库根目录执行：

```powershell
.\scripts\release-win-x64.ps1 -Tag v1.1.0
```

本地省略 `-Tag` 时直接采用项目版本，生成的文件位于 `artifacts/release/`。单独生成一种包、选择托管模式或复用已有发布目录的命令见[安装包构建说明](installer/README.md)。

## 常见问题

| 现象 | 检查方式 |
| --- | --- |
| 缺少 `vulkan-1.dll` | 从显卡厂商官网下载并更新支持 Vulkan 的 x64 驱动。 |
| 原生引擎无法加载或缺少 `vcomp140.dll` | 确认使用 x64 程序，并保留发行包中的运行库；源码运行时按上述步骤复制 OpenMP 运行库。 |
| 找不到模型或模型加载失败 | 检查模型目录名称、位置及 `.param` / `.bin` 文件是否完整，并确认所选模型与当前引擎匹配。 |
| 图片没有进入任务队列 | 检查文件格式和单张大小限制；超出限制的提示可在运行记录中查看。 |
| 不知道结果保存在哪里 | 查看系统设置中的输出目录；默认位置为程序目录下的 `output`。 |

## 第三方项目

- [Avalonia](https://github.com/AvaloniaUI/Avalonia)：桌面界面框架。
- [ncnn](https://github.com/Tencent/ncnn)：神经网络推理框架。
- [waifu2x-ncnn-vulkan](https://github.com/nihui/waifu2x-ncnn-vulkan)
- [realesrgan-ncnn-vulkan](https://github.com/nihui/realesrgan-ncnn-vulkan)
- [realsr-ncnn-vulkan](https://github.com/nihui/realsr-ncnn-vulkan)
- [srmd-ncnn-vulkan](https://github.com/nihui/srmd-ncnn-vulkan)

## 使用声明

不得将该程序用于任何商业及违法用途。
