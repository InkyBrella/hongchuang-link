# M1 反向传输前端续作记录（Windows → HarmonyOS）

## 1. 本轮目标

在不进入「开发诊断」的前提下，打通产品界面的单文件反向传输操作闭环，并完整保留现有扫码配对与 HarmonyOS → Windows 单向上传入口：

1. **Windows（WinUI 3）**：用户可在主界面选择一个本地文件、显式确认分享、查看当前分享状态（含文件名、字节数、分块大小、SHA-256 或未配对/待接入提示）并主动取消分享。
2. **HarmonyOS（ArkUI）**：用户可从正常业务入口（首页「设备 / 传输」工作区及配对互传页）查看配对状态、查找 Windows 分享、查看文件名与文件大小、发起/继续分块下载、查看进度与 SHA-256 校验结果，并通过系统文件保存选择器落盘保存。

## 2. 页面与代码范围

- **分支与工作树**：
  - 仓库：`D:\Workspace\HarmoryOS\HongChuang_Link`
  - 独立工作树：`D:\Workspace\HarmoryOS\HongChuang_Link-m1-reverse-frontend`
  - 分支：`gemini/m1-reverse-frontend`（基于包含 `afaa85b` 的 `main` 提交 `e954f20` 创建，不修改旧工作树，不直接提交、合并或推送 `main`）
- **Windows 端改动范围**：
  - `windows/HongChuangLink.App/MainWindow.xaml`：在主工作区（「设备」与「传输」页）提供「向手机分享文件」产品卡片与状态入口，不要求用户操作 M0 开发连接诊断区。
  - `windows/HongChuangLink.App/MainWindow.xaml.cs`：接入系统 `FileOpenPicker` 选文件、显式确认分享、状态刷新、取消分享、防重复点击互斥及窗口关闭/宿主停止时的状态同步。
  - `windows/HongChuangLink.App/Services/ReverseShareBridge.cs`：按 `protocol/reverse-transfer.md` 契约对接 `DiagnosticsHostService` 的 `PublishShareAsync`、`CancelShareAsync`、`GetShareStatus`；在后端契约尚未合入当前分支时如实返回「接口未合入、未发布局域网分享」，绝不将本地模拟状态伪装为真实分享成功或已联通。
- **HarmonyOS 端改动范围**：
  - `harmonyos/entry/src/main/ets/pages/Index.ets`：加载并刷新系统 Asset 中保存的真实配对摘要（`loadPairingSummary`），注册正常业务路由 `ReceiveShare`（接收电脑分享），并在返回首页时自动同步配对状态。
  - `harmonyos/entry/src/main/ets/components/TabsAndDetailViews.ets`：在「设备」页、「传输」页及设备详情中提供真实配对状态卡片与「接收电脑分享」「配对与发送文件」正常业务入口，覆盖未配对引导。
  - `harmonyos/entry/src/main/ets/diagnostics/DiagnosticsView.ets`：在 `pairingOnly`（正常扫码配对与发送页）模式下同时挂载现有 `DownloadPanel`，方便扫码配对后直接收发文件，同时保留完整上传能力。
  - `harmonyos/entry/src/main/ets/download/DownloadPanel.ets`：复用现有 `DownloadPanel` 组件，补齐「等待下载」阶段的文件大小展示、下载百分比进度条与防重入状态提示；**不重写** `DownloadConnection.ets`、`DownloadTask.ets`、配对或 SHA-256 校验逻辑。

## 3. 依赖的后端契约（依据 `protocol/reverse-transfer.md`）

- **网络侧（由 Windows 宿主与现有 `DownloadConnection.ets` 对接）**：
  - 复用 `POST /v1/pair` 签发的 Bearer 凭证、配对临时 CA、IP SAN 与服务端公钥 SHA-256 PIN。
  - `GET /v1/offers`：返回 `200 {"offers":[<offer>]}` 或空数组（`404` 亦视作暂无分享，`401` 视作凭证失效）。
  - `GET /v1/offers/{offerId}`：返回当前活动 offer（`404` / `410` 视为分享已取消、替换或失效）。
  - `GET /v1/offers/{offerId}/chunks/{offset}`：返回 `min(chunkSize, size - offset)` 字节原始块数据。
- **WinUI 本地服务侧（`DiagnosticsHostService`）**：
  - `PublishShareAsync(string selectedFilePath, CancellationToken cancellationToken = default)`：校验并发布单文件分享（计算整文件 SHA-256，新分享替换旧分享），返回活动 `ShareStatus`。
  - `CancelShareAsync(CancellationToken cancellationToken = default)`：撤销当前活动分享，旧 offer 置为 `410`。
  - `GetShareStatus()`：返回 `State`（`"none"` 或 `"active"`）及活动分享元数据（`OfferId`、`FileName`、`Size`、`Sha256`、`ChunkSize`，不含本机源文件路径）。
- **当前依赖到位情况**：
  - 后端分支 `codex/m1-reverse-backend`（`69ec6ba`）已无冲突合入，`DiagnosticsHostService` 已提供 `PublishShareAsync` / `CancelShareAsync` / `GetShareStatus`。
  - `windows/HongChuangLink.App/Services/ReverseShareBridge.cs` 已切换为对上述三个接口的编译期强类型直接调用，不再保留「接口未合入」的降级分支。

## 4. 验收条件

1. **状态与异常分支全覆盖**：
   - 未配对（两端均给出明确未配对提示与去扫码入口，不误报可分享/可下载）
   - 等待下载（查找成功后清晰展示文件名与文件大小）
   - 有进度（展示已下载字节数 / 总字节数与进度条）
   - 下载中断可继续（保留断点偏移，按钮切换为「继续下载」并可恢复）
   - 分享取消或失效（Windows 取消或更换分享后，手机端捕获 `404`/`410` 清理失效草稿并提示重新查找）
   - 校验后保存（完整下载并通过长度 + SHA-256 校验后才允许调用系统保存选择器落盘）
2. **交互防抖与入口要求**：
   - 选文件、确认分享、取消分享、查找分享、开始/继续下载、取消下载、选择保存位置均做忙态互斥，避免重复点击触发并发重复操作。
   - 全流程从正常业务入口完成，不要求进入「开发诊断」；保留原有扫码配对和 HarmonyOS → Windows 单向上传入口。
3. **构建与多环境验证**：
   - Windows 本机：`.NET SDK 10.0.404` Release 构建零警告零错误，`HongChuangLink.Tests` 全绿，实窗核查界面状态。
   - HarmonyOS 构建：DevEco Studio SDK（API 26 工具链，目标与兼容版本 API 24 `6.1.1(24)`）`hvigorw assembleHap` 构建通过；若 API 24 模拟器可用则完成界面走查。
   - 真机 WLAN 联调（待后端契约合入后在同一 WLAN 执行）：使用 **nova 14 Ultra**（设备号 `5KTUT25514009184`，HarmonyOS `OpenHarmony-7.0.0.111` / API 26）接收 1 个小文件和 1 个大于实际分块大小（> 1 MiB）的文件，核对手机落盘字节数与 SHA-256，并回归 HarmonyOS → Windows 单向上传。

## 5. 当前进度与验证记录

- **已完成项**：
  - [x] 阅读规范与协议文档并从 `main`（`e954f20`，含基线 `afaa85b`）建立独立工作树 `D:\Workspace\HarmoryOS\HongChuang_Link-m1-reverse-frontend` 与分支 `gemini/m1-reverse-frontend`。
  - [x] 完成 Windows WinUI 3 产品界面与桥接实现（`MainWindow.xaml`、`MainWindow.xaml.cs`、`Services/ReverseShareBridge.cs`）：支持「设备 / 传输」工作区选文件（`FileOpenPicker`）、待确认预览、显式确认分享、刷新分享状态、取消分享、连接会话一键停止与全程忙态防连点；按 `protocol/reverse-transfer.md` 对接 `DiagnosticsHostService` 的 `PublishShareAsync` / `CancelShareAsync` / `GetShareStatus`。
  - [x] 后端分支 `codex/m1-reverse-backend`（`69ec6ba`）无冲突合入，`ReverseShareBridge.cs` 已切换为对 `DiagnosticsHostService.PublishShareAsync` / `CancelShareAsync` / `GetShareStatus` 的编译期强类型直接调用。
  - [x] 完成 HarmonyOS ArkUI 正常业务入口与 `DownloadPanel` 体验接线（`pages/Index.ets`、`components/TabsAndDetailViews.ets`、`diagnostics/DiagnosticsView.ets`、`download/DownloadPanel.ets`）：在「设备」页、「传输」页、设备详情及「配对与文件互传」页接入「接收电脑分享」入口与独立页面 `ReceiveShareView`；覆盖未配对引导、等待下载展示文件名与字节大小、下载百分比进度条、中断继续、取消与校验后保存；完整保留扫码配对与单向上传入口，未重写 `DownloadConnection` / `DownloadTask` / 配对与校验核心逻辑。
  - [x] 修复 ArkUI V1 组件 `@Prop` 在 API 24 运行时不支持 `undefined` 初始化的问题，改用基础类型 `hasPairing` / `pairedEndpoint` / `pairedDeviceId` 承载配对状态。
  - [x] 完成两端构建与环境验证：
    - Windows 11 本机：`.NET SDK 10.0.404` 下 `dotnet build windows/HongChuangLink.slnx -c Release` 0 警告 0 错误；`HongChuangLink.Tests` 四组全量集成测试（含反向 offers 与分块下载）全部 PASS；实窗运行确认「向手机分享文件」卡片进入真实「未配对」引导状态。
    - HarmonyOS API 24 模拟器（`127.0.0.1:5555`）：`hvigorw assembleHap --no-daemon` 构建通过；使用临时包名安装并实测首页「电脑直连与文件收发」卡片及点击进入「接收电脑分享」未配对引导页正常，测试后已卸载临时包并还原包名。
- **待手工复核项**：
  - [x] 2026-12-06，`nova 14 Ultra`（`100.68.4.77/22`，API 26）与 Windows 11（`100.68.6.81/22`）在同一 WLAN 实测通过：从 WinUI 主界面选择并确认分享小文件 `4,321 B` 与超分块文件 `1,368,579 B`，手机在「接收电脑分享」查看文件名与大小、分块下载并通过 SHA-256 校验后保存至 Download，落盘 `stat` 与 `sha256sum` 全部与源文件一致；验证取消分享后手机端红色失效警示横幅 + 系统 Toast 复测通过；回归手机 → Windows 单向上传 `4,321 B` 至电脑收件箱通过，落盘大小与 SHA-256 一致。测试样本已清理。
- **已验证环境与依赖版本**：
  - Windows 11 本机：`.NET SDK 10.0.404`（`C:\Users\Sinis\.dotnet\dotnet.exe`），`Microsoft.WindowsAppSDK 1.8.260921001`，`QRCoder 1.7.0`。
  - HarmonyOS 构建工具：DevEco Studio（内置 Node / Hvigor，编译 SDK API 26，工程 `targetSdkVersion` / `compatibleSdkVersion` 为 `6.1.1(24)`）。
  - 已连接实体手机：`nova 14 Ultra`（HDC Target `5KTUT25514009184`，`OpenHarmony-7.0.0.111`，API 26）。
  - API 24 模拟器：`127.0.0.1:5555`，本轮已完成首页与接收分享页走查。
- **提交状态说明**：
  - 所有本轮前后端联调验收项已完成并通过审核提交。
