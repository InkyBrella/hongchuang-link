# Gemini 前端交接

## Windows

在 `windows/` 添加 WinUI 3 + XAML 应用项目。后端程序集位于 `HongChuangLink.Core` 与 `HongChuangLink.Host`，命令行程序 `HongChuangLink.Probe` 示范如何在本机复现连接。应用项目应引用后端项目，由窗口或应用生命周期选择何时启动、停止和释放宿主。

当前 M0 调用 `ProbeIdentity.Create(address)` 生成诊断用 CA 和服务器证书，再以 `ProbeHost.Build(address, port, identity.ServerCertificate)` 创建 Kestrel 宿主。由宿主持有诊断身份至关闭，按顺序调用 `StartAsync`、`StopAsync`，随后异步释放宿主并释放诊断身份。诊断仅用于开发。正式配对、设备能力和收件箱会由后端提供类型化 API。

Windows 可恢复上传接收端的当前 M1 契约见 [resumable-upload.md](resumable-upload.md)。上传路由仅在创建宿主时同时配置 bearer token 和存储根目录后挂载，现有 M0 调用保持关闭。配对凭证接入、设备间验收和产品收件箱仍待完成。

Windows 诊断宿主可用 `ProbeHost.Build(address, port, identity.ServerCertificate, onControlProbeReceived)` 接收合成消息回执。收到完整文本并与 [control-probe.txt](fixtures/control-probe.txt) 正文精确匹配时，宿主在回显前调用一次 `Action`。从回调更新 WinUI 时，使用 `DispatcherQueue` 切回界面线程。控制台探针会输出 `Received HongChuang-Link M0 WSS probe`。

[HongChuangLink.Media](../windows/HongChuangLink.Media/) 提供 Windows M0 的 `MediaFoundationH264.Decode`。输入为一段有限的 Annex B access unit 序列，输出为含宽高和紧密排布 NV12 像素的托管帧。当前用合成样本验证系统解码器，实时帧订阅、流切换和停止清屏将在投屏阶段接入。

首次配对页面应预留电脑设备名称、配对二维码、有效期、刷新和确认状态。端口、IP 和证书输入属于调试配置。界面可以使用 [device-states.json](fixtures/device-states.json) 合成数据，等后端正式状态模型交付后再绑定。

## HarmonyOS

迁移保留已有 ArkUI 页面作为联调入口。当前业务入口位于 `entry/src/main/ets/pairing`、`upload`、`download`。普通用户先扫码确认设备，再查看传输进度与收件内容。手动粘贴走 PasteButton 用户点击，后端读到文本后先形成草稿，发送需要单独确认。

实际分享、粘贴、通知与投屏授权接口在相应里程碑补齐。投屏画面由 Gemini 提供呈现容器，媒体解码和资源释放由后端负责。

## M0 诊断接线契约

[界面状态样例](fixtures/m0-ui-states.json) 是 schemaVersion 1 的合成数据。各数组可独立回放。每项的 `id` 仅标识测试场景，运行时状态使用 `state`、`errorCode` 及下方字段。错误码供界面本地化。当前连接探针已有诊断入口，以下命令是 Gemini 接线契约，类型化运行适配器、采集和剪贴板行为按路线图验收。

| 命令 | 参数与触发时机 | 状态 |
| --- | --- | --- |
| `startConnectionProbe` | 开发者点击测试，传入 `transport`（`https` 或 `wss`）、`address`（IPv4）、`port`（整数）、`caDer`（Base64）。HTTPS 另传 `pin`（Base64 SHA-256 SPKI）。 | `idle`、`checking`、`succeeded`、`offline`、`failed`。结果含 `transport`。 |
| `startScreenCapture` · `stopScreenCapture` | 本地按钮明确请求启动或结束。开始后等待系统确认，成功时才进入采集，系统停止与应用停止都更新状态。 | `idle`、`awaitingConsent`、`capturing`、`stopped`、`failed`。 |
| `readPasteboardForUserAction` | 在系统 PasteButton 成功点击回调内立即调用。一次点击读取一次，返回预览草稿。 | `idle`、`ready`、`empty`、`failed`。仅 `ready` 返回字符串 `text`，其他状态为 `null`。 |

各状态均含 `errorCode`。正常、等待和停止状态用 `null`。支持的诊断错误如下。

| 模块 | 错误码 |
| --- | --- |
| 连接 | `certificateRejected`（CA、IP 或 PIN 校验拒绝）、`deviceOffline`（端点无法连接）、`timeout`、`invalidInput`、`unexpectedResponse`、`connectionFailed` |
| 采集 | `permissionDenied`（系统未授权）、`captureFailed` |
| 剪贴板 | `emptyClipboard`（空或空字符串，状态 `empty`）、`nonTextClipboard`、`textTooLarge`、`readFailed` |

PasteButton 未授权时不调用读取命令。草稿的发送由独立命令处理。采集画面和草稿正文均留在临时内存或测试流程中，日志只记录结果类别。
