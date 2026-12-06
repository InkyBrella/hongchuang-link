# 鸿窗互联协议

## M0 连接诊断

| 请求 | 成功结果 |
| --- | --- |
| `GET https://<IPv4>:<port>/v1/health` | HTTP 200，响应见 [health.json](fixtures/health.json)。 |
| `wss://<IPv4>:<port>/m0/control-probe` | 服务回显 UTF-8 文本，支持消息分片，每条最多 4096 字节。 |

WebSocket 普通 HTTP 请求返回 400。二进制消息以 1003 关闭，超长消息以 1009 关闭。诊断连接最长 15 秒。手机调试页的 WSS 文本见 [control-probe.txt](fixtures/control-probe.txt)。

客户端使用本次探针的公开 CA，按服务器证书 IP SAN 验证目标。现有手机 HTTPS 诊断同时检查服务端公钥 PIN。WSS 使用 Network Kit 沙箱中的 PEM。拒绝用例需覆盖正确端点配错误 CA，以及正确 CA 配错误 IP SAN。

验证错误 IP SAN 时，在探针命令末尾追加 `--certificate-ip <不同于连接地址的 IPv4>`。`--host` 仍指定实际监听地址。连接实际监听端点，使用该探针打印的 CA 和 PIN（WSS 仅需 CA），两种连接均应拒绝证书。默认启动参数用于对照，两端 IP 一致时应成功。

本机自动化测试运行方式见 [Windows 构建说明](../README.md#windows)。跨设备测试只传合成样例，调试端点不接受配对、文本业务或文件请求。

## M1 会话配对

Windows 接收模式的二维码编码为 JSON，包含 `version`（当前为 `1`）、`baseUrl`（`https://<IPv4>:<port>`）、`caDer`（Base64 编码的 CA DER）、`spkiSha256`（Base64 编码的服务端 SPKI SHA-256）和 `token`（16 字节随机值，无填充 Base64URL）。手机对目标端点校验证书链、IP SAN 和公钥 PIN，不跟随重定向。不要保存或分享有效配对码。

手机确认后发送 `POST /v1/pair`，请求体为 JSON `{"token":"<invitation>"}`，上限 1024 字节。成功响应为 `201`，包含 `deviceId`（16 字节）和 `credential`（32 字节），均为无填充 Base64URL。无效 JSON、失效邀请和超限分别返回 `400`、`403`、`413`。同一邀请最多兑付一次，且两分钟到期；刷新或关闭二维码也会废弃尚未兑付的邀请。

手机将证书材料和上传凭证保存到系统 Asset。Windows 只在当前接收宿主会话内认可凭证；停止或重启宿主后需要重新生成二维码。更换网卡或端口时先停止当前宿主。当前只接受一台设备上传，不支持跨会话恢复配对。上传参数见[可恢复上传](resumable-upload.md)。

手工联调：两端接入同一可互访的局域网。在 WinUI「设备」选择手机可访问的 IPv4，点击「配对二维码」。在鸿蒙端「扫码配对」内扫描并确认，选择一个合成测试文件发送。Windows 打开「收件箱 → 实际接收」并刷新，核对名称、字节数及收件目录中的 SHA-256。先传小文件，再传一个超过 1 MiB 的样本覆盖多分块。

## M1 Windows → HarmonyOS 下载

现有手机分块下载代码与 Windows WinUI 后端接口见[反向传输契约](reverse-transfer.md)。单次配对宿主会话只发布一个由用户显式选择的文件，仍使用现有配对 bearer 凭证；无目录浏览或本机路径接口。

## 后续接口

M1 产品控制连接、M2 应用分享与 M3 媒体连接将在实现时补充协议及验收样例。

3A 阶段新增的局域网 UDP 发现（端口 45876）、`GET /v1/discover/info`、免扫码请求配对、持久设备表与 `wss://<IPv4>:<port>/v1/control` 持久控制通道，详见[局域网发现与持久控制通道契约](discovery-and-control.md)。
