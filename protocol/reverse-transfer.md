# Windows → HarmonyOS 单文件反向传输

本协议复用当前宿主的 HTTPS 身份和 `POST /v1/pair` 创建的设备凭证。只允许当前 `PairingSession` 已配对设备使用 offer 路由；每个宿主会话最多发布一个用户显式选择的文件。协议响应、日志和供 WinUI 查询的状态不包含源文件本机路径。

## HarmonyOS 下载端现有契约

实现依据为 `harmonyos/entry/src/main/ets/download/DownloadConnection.ets` 与 `DownloadTask.ets`。手机从系统 Asset 读取与 `deviceId` 匹配的配对记录，所有请求携带 `Authorization: Bearer <credential>`，逐请求校验证书链、配对 CA、公钥 SHA-256 PIN 和 HTTPS 地址，禁止重定向。

offer JSON 使用 camel-case 字段：`offerId`（22 字符无填充 Base64URL 标识）、`fileName`（单一文件名，不含路径分隔符或控制字符）、`size`（0 至 8 GiB 的字节数）、`sha256`（64 位小写十六进制 SHA-256）和 `chunkSize`（1、2 或 4 MiB）。HarmonyOS 当前最多接受一个 offer；零个表示暂无分享，多于一个或字段不合法会拒绝响应。

| 请求 | 成功响应 | 现有客户端对状态码的处理 |
| --- | --- | --- |
| `GET /v1/offers` | `200 application/json`，`{"offers":[<offer>]}`；无分享时数组为空 | `404` 也解释为暂无分享；`401` 提示凭证失效；其他非 `200` 报 HTTP 状态。 |
| `GET /v1/offers/{offerId}` | `200 application/json`，单个 offer 对象 | `404` 或 `410` 视为分享已失效/更换，要求重新查找；`401` 提示重新配对。客户端对比 ID、size、SHA-256 和 chunkSize。 |
| `GET /v1/offers/{offerId}/chunks/{offset}` | `200 application/octet-stream`，长度为 `min(chunkSize, size - offset)` 的原始文件字节 | `404` 或 `410` 视为分享已失效/更换；`401` 提示重新配对；其他非 `200` 报 HTTP 状态。客户端还检查响应字节长度。 |

下载前客户端先获取 offer 状态；开始和续传时重新验证状态。每块按 offer 的 `chunkSize` 从当前 `offset` 写入手机临时文件并持久化进度。下载完成后重新核对总字节数和 SHA-256，只有校验成功才允许交给保存位置。取消下载清理临时文件和草稿。客户端接受的 offer 大小与分块粒度由 `UploadFile.ets` 的 8 GiB 上限及 1/2/4 MiB 校验定义。

## Windows 配对宿主行为

所有 offer 路由使用现有配对 bearer 凭证。未配对或凭证不匹配返回 `401 {"code":"unauthorized"}`。未启用配对功能的诊断宿主不映射 offer 路由。无活动分享时列表仍返回 `200 {"offers":[]}`。未知 offer 返回 `404 {"code":"offer_not_found"}`；已取消、已替换或源文件失效的 offer 返回 `410 {"code":"offer_gone"}`。offer 没有基于时间的过期机制。响应设置 `Cache-Control: no-store`。宿主停止后 HTTPS 服务停止，旧连接无法继续取块。

chunk offset 必须是非负十进制整数，非数字或负值返回 `400 {"code":"invalid_offset"}`。offset 超出文件范围、等于 EOF、或未按 chunkSize 对齐时返回 `416 {"code":"invalid_offset"}`。成功响应不缓存，服务器只返回选定文件数据，不将本机路径写入 JSON 或错误消息。发布时计算整文件 SHA-256，并保存每块的摘要；读取块时若源文件丢失、不可读、元数据改变或对应块已变化，服务器将活动 offer 置为失效并返回 `410`；之后该 offer 不再提供数据。

替换发布成功后，先前 offer 立即失效。取消分享后，活动状态清空，旧 offer 返回 `410`。新宿主会话不会恢复旧分享。Windows 不提供任意文件路径 HTTP 接口，手机只能枚举和读取当前活动 offer。

## WinUI 后端调用契约

`DiagnosticsHostService` 为 WinUI 提供下列本地调用。所选路径仅作为本机调用参数传入服务，不进入网络协议或返回状态。

| 调用 | 参数与结果 |
| --- | --- |
| `Task<ShareStatus> PublishShareAsync(string selectedFilePath, CancellationToken cancellationToken = default)` | 仅在配对完成的宿主会话中校验并显式发布所选文件；成功返回 `State = "active"` 和活动分享元数据。新文件完成校验后才替换原分享，失败时保留原分享。拒绝目录、不可读文件、超过 8 GiB、无效文件名或发布期间变化的文件。文件无效和超限通过 `ShareException` 的 `invalid_file` / `file_too_large` 错误码报告，未完成配对时抛出 `InvalidOperationException`。 |
| `Task<ShareStatus> CancelShareAsync(CancellationToken cancellationToken = default)` | 撤销当前分享并返回 `State = "none"`；无活动分享时可重复调用。完成后旧 offer 返回 `410`。 |
| `ShareStatus GetShareStatus()` | 同步返回 `State = "none"` 或 `State = "active"`。活动状态只含 `offerId`、`fileName`、`size`、`sha256` 与 `chunkSize`；无活动分享时上述元数据均为 `null`。 |

固定分块大小为 `1 MiB`，与 HarmonyOS 上传端现有 `uploadChunkSize` 一致。发布时文件整体大小和 SHA-256 在 WinUI 后端中计算，不要求 WinUI 传递文件元数据。

`StopHostAsync` 和服务释放也会取消分享。每个配对宿主实例拥有独立分享状态，不跨宿主会话复用。

WinUI 本轮仅需在现有选中文件入口调用发布/取消并读取状态；本轮不改 XAML、`MainWindow`、产品页面或 `DownloadPanel` 界面。
