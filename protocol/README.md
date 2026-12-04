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

## 后续接口

M1 将在这里定义 `/v1/pair`、`/v1/control`、传输和分享接口，M3 增加独立的媒体连接。协议在端点实现时补齐可重放样例、消息上限、版本和错误码。
