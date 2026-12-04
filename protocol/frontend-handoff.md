# Gemini 前端交接

## Windows

在 `windows/` 添加 WinUI 3 + XAML 应用项目。后端程序集位于 `HongChuangLink.Core` 与 `HongChuangLink.Host`，命令行程序 `HongChuangLink.Probe` 示范如何在本机复现连接。应用项目应引用后端项目，由窗口或应用生命周期选择何时启动、停止和释放宿主。

当前 M0 调用 `ProbeIdentity.Create(address)` 生成诊断用 CA 和服务器证书，再以 `ProbeHost.Build(address, port, identity.ServerCertificate)` 创建 Kestrel 宿主。由宿主持有诊断身份至关闭，按顺序调用 `StartAsync`、`StopAsync`，随后异步释放宿主并释放诊断身份。诊断仅用于开发。正式配对、设备能力和收件箱会由后端提供类型化 API。

[HongChuangLink.Media](../windows/HongChuangLink.Media/) 提供 Windows M0 的 `MediaFoundationH264.Decode`。输入为一段有限的 Annex B access unit 序列，输出为含宽高和紧密排布 NV12 像素的托管帧。当前用合成样本验证系统解码器，实时帧订阅、流切换和停止清屏将在投屏阶段接入。

首次配对页面应预留电脑设备名称、配对二维码、有效期、刷新和确认状态。端口、IP 和证书输入属于调试配置。界面可以使用 [device-states.json](fixtures/device-states.json) 合成数据，等后端正式状态模型交付后再绑定。

## HarmonyOS

迁移保留已有 ArkUI 页面作为联调入口。当前业务入口位于 `entry/src/main/ets/pairing`、`upload`、`download`。普通用户先扫码确认设备，再查看传输进度与收件内容。手动粘贴走 PasteButton 用户点击，后端读到文本后先形成草稿，发送需要单独确认。

实际分享、粘贴、通知与投屏授权接口在相应里程碑补齐。投屏画面由 Gemini 提供呈现容器，媒体解码和资源释放由后端负责。
