# 鸿窗互联 · HongChuang-Link

鸿窗互联面向同一局域网内的 HarmonyOS 手机和 Windows 电脑。首次连接从电脑显示配对码、手机扫码并确认开始。按阶段交付文件、图片、文本和链接互传，以及由手机授权的无声投屏。

| 目录 | 用途 |
| --- | --- |
| [harmonyos/](harmonyos/) | 独立 DevEco Studio 工程，包含 ArkTS 业务逻辑、导航页面和诊断入口。 |
| [windows/](windows/) | 独立 Visual Studio 工程，包含 WinUI 3 桌面端、C#/.NET 后端、控制台验证程序和集成测试。 |
| [protocol/](protocol/) | 双端协议说明与机器可读测试样例。 |

## HarmonyOS

用 DevEco Studio 打开 `harmonyos/`。目标和最低运行版本都是 HarmonyOS 6.1.1（API 24）。本机使用 DevEco Studio 随附的 API 26 编译 SDK。

可以在 PowerShell 中从仓库根目录构建。将 `$deveco` 改为本机安装路径。

```powershell
$deveco = 'D:\DevEco Studio'
$env:DEVECO_SDK_HOME = Join-Path $deveco 'sdk'
$env:JAVA_HOME = Join-Path $deveco 'jbr'
$env:Path = "$env:JAVA_HOME\bin;$env:Path"
Set-Location harmonyos
& (Join-Path $deveco 'tools\hvigor\bin\hvigorw.bat') --mode module -p module=entry@default -p product=default -p buildMode=debug assembleHap --no-daemon
```

在 `harmonyos/entry/build/default/outputs/default/` 查看 HAP。真机调试时在 DevEco Studio 中使用自动签名。提交前检查暂存区，确保 `build-profile.json5` 中的本机签名配置及签名材料留在 Git 外。

## Windows

用 Visual Studio 打开 [HongChuangLink.slnx](windows/HongChuangLink.slnx)，或从仓库根目录运行以下命令。使用 .NET 10 SDK。

```powershell
Set-Location windows
dotnet build HongChuangLink.slnx -c Release
dotnet run --project HongChuangLink.Tests -c Release
dotnet run --project HongChuangLink.Probe -c Release -- --host 127.0.0.1 --port 8443
```

探针在 Windows 本机验证 HTTPS 和 WSS。跨设备联调时，由开发者替换命令中的回环地址为电脑测试网卡地址。探针每次启动生成临时 CA 和服务器证书。从控制台取本次 CA 与公钥 PIN，在手机现有调试页验证。`Ctrl+C` 停止探针。

Windows 桌面端采用 WinUI 3 + XAML（位于 [windows/HongChuangLink.App](windows/HongChuangLink.App/)）。当前可从 [M0 协议说明](protocol/README.md)复现连接演示，并在[路线图](docs/roadmap.md)查看兼容和进度记录。
