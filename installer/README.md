# X.SuperResolution Windows 安装包

NSIS 负责文件安装、快捷方式、注册和卸载，原生 C++ 插件负责无边框界面。安装器使用石墨绿的亮色与暗色外观，颜色取自本项目的 `WorkbenchColors.axaml`。

## 构建

在仓库根目录执行以下命令，即可生成 NativeAOT 的 Full 绿色版、Thin 绿色版和 NSIS 安装包。三个包共用同一次完整发布的主程序和运行库，只有 Thin 归档会剔除模型目录。[发行文件清单与 GitHub 标签发布步骤](../README.md#构建发布包)

```powershell
.\scripts\release-win-x64.ps1
```

脚本读取 `Directory.Build.props` 的三段版本。可用 `-Tag v1.1.0` 在本地执行与 CI 相同的标签校验。三个包及对应的 SHA-256 校验文件全部生成成功后才替换 `artifacts/release/`，上一套文件保留在同级的 `release.previous-<ID>/`。

单独构建安装包时，可按需运行其中一条命令。

```powershell
.\scripts\build-installer.ps1
# 托管单文件完整安装包
.\scripts\build-installer.ps1 -NativeAot:$false
```

需要 Windows x64、.NET 10 SDK、NSIS 3 Unicode、Visual Studio / Build Tools 的“使用 C++ 的桌面开发”工作负载及 Windows SDK。脚本自动定位 MSVC、SDK、NSIS 和可再分发的 x64 `vcomp140.dll`。单独构建安装包不需要 7-Zip；生成 Full/Thin 压缩包时需要 `7z`。

默认使用 NativeAOT，NCNN、Skia、HarfBuzz、ANGLE 和 OpenMP 的 DLL 与 x64 本机 EXE 一起安装。显式选择托管模式时，自包含单文件客户端在运行时解出内嵌的原生依赖，OpenMP 仍随包分发。两种安装模式都校验并安装全部内置模型，使用同一应用标识，支持原目录升级。目标电脑需要支持 Vulkan 的显卡驱动。

| 产物 | 路径 |
| --- | --- |
| 托管 Full / Thin 发布目录 | `artifacts/publish/win-x64-full/`、`artifacts/publish/win-x64-thin/` |
| NativeAOT 完整发布目录 | `artifacts/publish/win-x64-nativeaot/` |
| 单独发布 NativeAOT Thin 的目录 | `artifacts/publish/win-x64-nativeaot-thin/` |
| 托管安装包 | `artifacts/installer/X.SuperResolution-Setup-<版本>-win-x64.exe` |
| NativeAOT 安装包 | `artifacts/installer/X.SuperResolution-Setup-<版本>-win-x64-nativeaot.exe` |
| 校验文件 | 安装包旁的 `.exe.sha256` |
| 自动生成内容 | `installer/generated/`，已加入 Git 忽略 |
| NativeAOT 安装元数据和插件 | `installer/generated/nativeaot/` |

复用已有的完整发布目录时，需要选择与目录匹配的编译模式：

```powershell
.\scripts\build-installer.ps1 -SkipPublish
.\scripts\build-installer.ps1 -NativeAot:$false -SkipPublish
.\scripts\build-installer.ps1 -SkipPublish -PublishDir 'D:\Release\SuperResolution'
.\scripts\build-installer.ps1 -MakeNsisPath 'D:\Tools\NSIS\makensis.exe'
```

`-SkipFullPublish` 是 `-SkipPublish` 的兼容别名。指定自定义发布目录时需要同时使用 `-SkipPublish`。直接编译同样会重新生成元数据、清单和原生 DLL：

```powershell
makensis .\installer\X.SuperResolution.nsi
makensis /DPUBLISH_FLAVOR=Full .\installer\X.SuperResolution.nsi
makensis /DPUBLISH_DIR=D:\Release\SuperResolution .\installer\X.SuperResolution.nsi
```

## 自动生成内容

| 文件 | 用途 |
| --- | --- |
| `Generated.AppInfo.nsh` | 读取求值后的 MSBuild 属性和 EXE 实际四段版本、公司、版权、图标及输出路径 |
| `Generated.Payload.nsh` | 枚举发布文件，生成安装、按字节更新进度、精确卸载及空目录清理宏 |
| `payload-manifest.txt` | 记录安装器拥有的文件，供后续升级清理过期文件 |
| `Generated.Theme.h` | 从 `WorkbenchColors.axaml` 生成两套主题的 23 个语义颜色 |
| `build-info.json` | 记录确切安装包路径、版本、单文件／自包含状态、文件数量与大小 |

生成安装器元数据前，脚本核对发布 EXE 的产品版本、文件版本与项目的 `Version`。安装界面与 Windows 卸载项使用三段产品版本。托管模式读取 .NET bundle 清单及内嵌运行配置。NativeAOT 模式通过 MSVC 的 `dumpbin /exports` 校验 EXE 的 `DotNetRuntimeDebugHeader` 导出，并检查旁置 DLL 的 PE 架构。两种模式都会检查 x64、OpenMP，以及三个引擎全部内置模型的参数和权重文件。

## 界面与安装行为

- 无系统标题栏，可拖动、最小化、关闭和切换主题。安装、进度、完成、错误及卸载均使用相同的界面。
- 窗口与按钮使用内存缓冲绘制；悬停只在进入和离开时更新，静态内容缓存，进度由独立线程每 40 ms 合并读取，避免阻塞文件解压。
- 目录输入框的正常、只读与禁用状态均采用当前主题背景。支持高 DPI、键盘操作和减少动画设置，最小化时暂停装饰动画。
- 默认安装到 `%LOCALAPPDATA%\Programs\X.SuperResolution`，仅注册当前用户，无需管理员权限，可选择桌面快捷方式。
- 使用与应用相同的互斥量 `X.Lucifer.SuperResolution`，运行中的客户端或正在写入的另一个安装器会阻止安装／卸载。
- 选择已有安装的目录时，安装器显示“更新”，在原目录覆盖程序文件，并按已有安装清单移除过期的程序文件。已登记的旧版没有清单时，更新会建立新清单。
- 卸载后可以直接选择原来的非空目录重新安装。浏览器选中的文件夹就是程序的目标目录，名称可以自定义。安装保留 `settings.json`、`output/` 及其他与安装包不同名的文件。
- 卸载只删除清单内的程序、模型和运行库，清理快捷方式及注册信息；保留原图、`output/`、`settings.json` 和其他用户文件，根目录仅在为空时删除。

## Full、Thin 与 NativeAOT 发布

```powershell
.\scripts\publish-win-x64-full.ps1
.\scripts\publish-win-x64-thin.ps1
# 可选的托管单文件模式
.\scripts\publish-win-x64-full.ps1 -NativeAot:$false
.\scripts\publish-win-x64-thin.ps1 -NativeAot:$false
# 仅发布，不创建 7z
.\scripts\publish-win-x64-full.ps1 -SkipArchive
```

单独发布时，输出写入上表对应目录，压缩包位于 `artifacts/packages/`。默认的完整包与精简包分别为 `X.SuperResolution-win-x64-nativeaot.7z` 和 `X.SuperResolution-win-x64-nativeaot-thin.7z`。NativeAOT 使用独立的编译缓存。发布成功并通过验证后，旧目录会重命名为 `.previous-<ID>` 备份。

## 静默安装与卸载

```powershell
& '.\X.SuperResolution-Setup-<版本>-win-x64.exe' /S /D=D:\Apps\X.SuperResolution
& 'D:\Apps\X.SuperResolution\Uninstall.exe' /S
```

`/S` 区分大小写；`/D` 放在最后，目录参数不加引号。静默安装不启动应用。退出码：`0` 成功，`1602` 取消，`1603` 路径、文件或占用错误，`1633` 系统不支持。

## 界面预览

生成元数据后可编译同源预览程序：

```powershell
.\installer\Build-NsisSkin.ps1 -OutputDir .\installer\generated\nativeaot -Preview
.\installer\generated\nativeaot\InstallerSkinPreview.exe
.\installer\generated\nativeaot\InstallerSkinPreview.exe --render .\artifacts\installer-preview
```

预览模式不安装、注册或卸载应用，使用演示数据展示交互；`--render` 输出两套主题的各步骤与 100% / 150% 缩放图像。安装包未配置数字签名，正式发布可使用发布方证书签名。
