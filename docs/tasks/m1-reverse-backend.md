# M1 Windows → HarmonyOS 反向传输续作记录

## 目标与约束

- 目标：在当前已配对宿主会话中，Windows 明确发布一个用户选中的文件，已配对 HarmonyOS 设备能发现分享、按块下载并校验 SHA-256。
- 不做：新增配对机制、目录分享、投屏、通知、剪贴板同步；不修改 XAML、MainWindow、产品页面或 DownloadPanel 界面。
- 安全与生命周期：同一时刻最多一个活动分享；仅当前 PairingSession 设备凭证可读取；对外不返回本机路径；取消、替换、宿主停止或源文件失效后，旧 offer 不得继续读取。
- 基线：已验收提交 `afaa85b`，原仓库 `D:\Workspace\HarmoryOS\HongChuang_Link` 的 `main`。
- 工作区：独立 worktree `C:\Users\Sinis\.codex\worktrees\m1-reverse-backend\HongChuang_Link`，分支 `codex/m1-reverse-backend`。禁止改动原 M0 worktree，不提交、合并或推送 `main`。
- nova 14 Ultra：2026-12-05 已完成 API 26 实机反向传输验收，使用正式客户端通过 WLAN 配对，发现并下载完整测试文件，设备端 SHA-256 与 Windows 源文件一致。具体记录见下方。
- 验收：用 `D:\dotnet\dotnet.exe` 构建 Windows Release 并运行全量集成测试；覆盖无分享、未授权、正常分块、错误偏移、取消/替换后旧分享失效，并回归配对及 HarmonyOS 上传。按仓库 `AGENTS.md` 审查暂存差异并执行 `git diff --cached --check` 后，按独立功能提交本分支。
- 真机验收：没有运行或无法复现的 API 24 模拟器与 API 26 实体机用例标为待验收；不得把 Windows 测试写成设备通过。签名、凭证和测试文件不入 Git。

## 工作进度

### 已完成

- [x] 核对基线提交及原仓库状态。`main` HEAD 为 `afaa85b`，起始工作树干净；旧 M0 worktree 单独存在且未触碰。
- [x] 从 `afaa85b` 新建独立 worktree 和 `codex/m1-reverse-backend` 分支。
- [x] 对照现有 `DownloadConnection.ets`、`DownloadTask.ets`、配对客户端及 Windows Host 下载相关实现。现有客户端只接受 0 或 1 个 offer，使用配对 bearer 凭证，请求 offer 状态并按固定 chunkSize 下载，最终校验文件长度和 SHA-256。
- [x] 编写 `protocol/reverse-transfer.md`，记录现有手机字段和状态码解释、Windows offer 路由行为、WinUI 发布/取消/状态接口及单活动分享生命周期。
- [x] 更新 `protocol/README.md` 并新建 `protocol/frontend-handoff.md`，将接线契约同步给前端后再实施 Host 路由。
- [x] 新增 `ShareStore`，在配对宿主会话内仅发布一个显式选中的文件，校验文件名、可读性、大小与 SHA-256，固定提供 1 MiB 分块；逐块摘要校验确保源数据变化后撤销 offer。失败的替换保留原分享，状态和错误不包含源路径。
- [x] 在配对宿主映射 offer 列表、详情和分块路由，并对每个请求使用现有 `PairingSession.IsAuthorized` 校验；响应禁用缓存。实现 `DiagnosticsHostService.PublishShareAsync`、`CancelShareAsync`、`GetShareStatus`，并在停止服务时撤销分享。
- [x] 扩充配对宿主集成测试，覆盖无分享、匿名与错误 bearer、offer 字段和路径不泄露、缓存头、完整分块、偏移错误、替换/取消/宿主停止、源删除和同长度同时间戳内容变化；原配对和手机上传测试继续运行。

### 实际验证

- 命令：`git status --short --branch`、`git log -8 --oneline --decorate`、`git show --no-patch afaa85b`。
- 结果：基线为 `afaa85b490706424a2f18c5fe5fee5e833f24c4e`；主仓库起始工作树干净，当前 branch `main`。
- 命令：读取 `AGENTS.md`、`docs/roadmap.md`、`protocol/README.md`、HarmonyOS 下载业务代码以及 Windows Host/DiagnosticsHostService/集成测试。
- 结果：现有配对 Host 使用 `PairingSession.IsAuthorized` 保护上传路由；下载业务请求契约已存在于 ArkTS 客户端，Windows offer 路由及发布 API 尚未实现。
- 命令：人工对照 `DownloadConnection.ets`、`DownloadTask.ets`、`PairingConnection.ets` 与新 `protocol/reverse-transfer.md`。
- 结果：文档字段、认证方式、offer 重新验证、分块长度检查与最终 SHA-256 校验和现有客户端一致；API 24/26 设备侧测试尚未运行。
- 命令：核对 `protocol/README.md` 与 `protocol/frontend-handoff.md` 中的 M1 反向传输链接及接线说明。
- 结果：前端接线入口已更新，含服务调用签名和路径不出现在状态中的要求。
- 命令：检查当前 worktree 及其父目录中的 `AGENTS.md`。
- 结果：文件未随基线检出；本轮按用户消息直接提供的仓库开发与提交要求执行。
- 命令：`D:\DevEco Studio\sdk\default\openharmony\toolchains\hdc.exe list targets` 及 `hdc -t 5KTUT25514009184 shell param get const.product.model`、`param get const.ohos.apiversion`、`param get const.product.software.version`。
- 结果：nova 14 Ultra 已连接，设备报告 `MRT-AL10`、API 26、HarmonyOS `7.0.0.111(SP12C00E111R5P2)`；本轮尚未安装或运行反向下载。
- 命令：`D:\dotnet\dotnet.exe build windows/HongChuangLink.slnx -c Release`。
- 结果：解决方案 Release 构建成功，0 警告、0 错误。
- 命令：`D:\dotnet\dotnet.exe run --project windows/HongChuangLink.Tests -c Release`。
- 结果：最终 Windows Release 构建为 0 警告/错误；HTTPS/WSS、可恢复上传、配对及反向 offer/分块、Windows Media Foundation H.264 四组测试全部通过。反向传输测试还核对源文件 SHA-256 与 offer 元数据一致，两个下载块与原文件逐字节一致。
- 命令：由本机 OpenCode 默认 DeepSeek 模型按限定文件范围补充集成断言后，重新独立运行上述 Windows Release 构建和集成测试。
- 结果：Host 路由/WinUI 服务接口与协议签名相符；最终集成测试增加错误凭证、失效 offer 的分块请求、取消后的空列表、停止宿主前活动分享、响应无缓存、无效替换保留旧分享及源文件同长度同时间戳内容变更检查。最终完整构建和集成测试通过。
- 命令：`$env:DEVECO_SDK_HOME='D:\DevEco Studio\sdk'; D:\DevEco Studio\tools\hvigor\bin\hvigorw.bat --mode module -p module=entry@default -p product=default -p buildMode=debug assembleHap --no-daemon`。
- 结果：HarmonyOS API 24 target 工程 HAP 构建成功。首次未设置 `DEVECO_SDK_HOME` 的尝试被 SDK 配置检查拒绝，使用当前已安装 SDK 的进程级环境变量重试成功。编译输出含现存 ArkTS 异常处理/系统能力警告，且工程没有配置签名；因此未安装到 nova 14 Ultra，也未声称设备反向下载通过。
- 命令：`git diff --cached --check`；审核 `git diff --cached --name-only` 与各文件 staged diff。
- 结果：暂存差异空白检查通过，内容仅含协议、路线图、续作记录、Host、DiagnosticsHostService 与集成测试；没有 XAML、凭证或测试文件。

### 当前未解决

- 现有 `DownloadConnection.ets` 与 `DownloadTask.ets` 已实现发现、重新核对 offer、分块落盘及最终 SHA-256 校验。本分支 HAP 编译通过，nova 14 Ultra 使用已安装的正式客户端调试包完成联调。
- nova 14 Ultra（MRT-AL10 / API 26 / HarmonyOS 7.0.0.111）和 API 24 模拟器的反向下载均已验收。API 24 模拟器的正式客户端扫码/设备授权 UI 与手机上传兼容性仍待复测。
- WinUI 页面尚未接入本轮提供的服务调用；按任务约束，本轮未修改 XAML、`MainWindow`、产品页面或 `DownloadPanel`。

### 2026-12-05 nova 14 Ultra 联调准备

- [x] HDC 已识别 nova 14 Ultra，设备型号为 `MRT-AL10`，API 26，HarmonyOS `7.0.0.111(SP12C00E111R5P2)`；已安装的 `com.example.HWtransfer` 调试包可启动。
- [x] Windows WLAN 与手机 `wlan0` 位于同一 `/22` 子网。手机进入开发诊断页并启动系统扫码器。
- [x] 随后使用新的配对码完成真实配对；Windows Host 日志确认 `PAIRED`，正式诊断页显示已配对 Windows `100.68.6.81:8443`，设备 ID 为 `8KN1xf2pihGuu02YfcwcQQ`。
- [x] Windows Host 配对成功后发布 `m1-reverse-fixture.bin`，大小 `1,048,713` 字节，offer SHA-256 为 `2da6a10998237f60868ff8b625ad85f72bc80d84211f0bb8f1722133511cf5bc`。鸿蒙正式下载面板显示接收 `1,048,713 / 1,048,713` 字节及“SHA-256 校验通过”。
- [x] 在文件保存选择器中将文件保存到 Download；使用 HDC 对设备落盘文件执行 `stat` 和 `sha256sum`，文件大小为 `1,048,713`，SHA-256 与 Windows 源文件及 offer 元数据完全一致。Windows 与手机使用同一 `/22` WLAN 子网，本次为直接 WLAN 联调。
- 实际命令：`D:\DevEco Studio\sdk\default\openharmony\toolchains\hdc.exe list targets`、`hdc shell param get const.product.model`、`hdc shell param get const.ohos.apiversion`、`hdc shell param get const.product.software.version`、`hdc shell ifconfig wlan0`、`hdc shell bm dump -n com.example.HWtransfer`、`hdc shell aa start -a EntryAbility -b com.example.HWtransfer`、`hdc shell uitest uiInput click 636 795`。
- 实际命令：`D:\DevEco Studio\sdk\default\openharmony\toolchains\hdc.exe -t 5KTUT25514009184 shell uitest dumpLayout`、`uitest uiInput click`、`shell stat /storage/media/100/local/files/Docs/Download/m1-reverse-fixture.bin`、`shell sha256sum /storage/media/100/local/files/Docs/Download/m1-reverse-fixture.bin`。

### 2026-12-05 API 24 模拟器反向下载验收

- [x] HDC 识别 `127.0.0.1:5555` 为 API 24 `emulator`；模拟器可访问 Windows WLAN 地址 `100.68.6.81`。
- [x] 启动 Git 外的临时 Windows 宿主，监听 `100.68.6.81:8444` 并生成一次性邀请和 1,048,713 字节测试文件。使用独立 API 24 调试 HAP（`com.example.hongchuanglink.reversefixture`），经 HDC 将邀请放入应用私有 `filesDir` 后启动。测试 HAP 调用仓库现有配对、凭证保存、offer 下载和 SHA-256 校验业务代码。
- [x] HAP `hilog` 输出 `PASS bytes=1048713 sha256=2da6a10998237f60868ff8b625ad85f72bc80d84211f0bb8f1722133511cf5bc`。将模拟器 `download.part` 拉回本机临时目录后，文件长度为 1,048,713，`Get-FileHash -Algorithm SHA256` 与 Windows 源文件一致。
- [x] 测试结束后停止临时宿主并清除模拟器测试邀请、下载文件和配对凭证。测试 HAP、宿主工程和测试数据均未进入 Git。
- 实际命令：`D:\DevEco Studio\sdk\default\openharmony\toolchains\hdc.exe list targets`、`hdc -t 127.0.0.1:5555 shell param get const.ohos.apiversion`、`hdc -t 127.0.0.1:5555 shell ping -c 1 -W 2 100.68.6.81`、`hdc -t 127.0.0.1:5555 file send -b com.example.hongchuanglink.reversefixture <临时邀请文件> ./data/storage/el2/base/haps/entry/files/hcl-invite.json`、`hdc -t 127.0.0.1:5555 shell hilog -x -T HclReverse24`、`hdc -t 127.0.0.1:5555 file recv -b com.example.hongchuanglink.reversefixture ./data/storage/el2/base/haps/entry/files/download.part <临时回拉文件>`、`Get-FileHash -Algorithm SHA256`。
- 实际命令：`hdc -t 127.0.0.1:5555 shell bm clean -d -n com.example.hongchuanglink.reversefixture` 清除独立测试包数据。
- 实际命令：`D:\dotnet\dotnet.exe build windows/HongChuangLink.slnx -c Release` 和 `D:\dotnet\dotnet.exe run --project windows/HongChuangLink.Tests -c Release --no-build`。
- 结果：Windows Release 全解方案构建成功，0 警告、0 错误。全量集成测试中 HTTPS/WSS、可恢复上传、配对/反向下载和 H.264 四组全部通过。
- 未解决项：WinUI 页面接线和更广的 M1 配对、撤销及故障恢复验收仍未完成。
- 下一步：WinUI 前端接入 `DiagnosticsHostService` 发布、取消和状态读取 API 后，在 nova 14 Ultra 上验收实际页面触发的 Windows → HarmonyOS 下载闭环。

### 下一步

1. WinUI 前端调用已交付的 `DiagnosticsHostService` 发布、取消和状态读取接口，在 nova 14 Ultra 上验收页面触发的端到端 WLAN 下载。
2. 在 API 24 模拟器复测正式客户端扫码、设备授权和手机上传。
