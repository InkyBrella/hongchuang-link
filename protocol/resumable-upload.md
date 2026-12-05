# M1 Windows resumable upload API

This contract describes HarmonyOS-to-Windows upload. Persistent pairing, device revocation, and Windows-to-HarmonyOS transfer are outside this slice.

## Enable the routes

`ProbeHost.BuildForPairing` accepts the bearer credential issued by [session pairing](README.md#m1-会话配对). It isolates partial uploads by host session so a previous device does not block a new one. The diagnostic host leaves upload routes disabled unless a caller explicitly supplies both a bearer token and a storage root, as in local integration tests.

Partial files are stored under `sessions/<session>/uploads/` with session pairing, or `uploads/` with a fixed test token. Verified files are moved into the shared `inbox/` on the same volume. The server generates all upload IDs and filesystem paths. WinUI uses `%USERPROFILE%\Downloads\HongChuangLink\inbox` and reads completed files into its actual-receive list.

## Requests

Every route requires `Authorization: Bearer <credential>`.

| Method and path | Request | Result |
| --- | --- | --- |
| `POST /v1/uploads` | JSON metadata | `201` for a new upload, `200` for an idempotent retry |
| `GET /v1/uploads/{uploadId}` | None | Current committed status |
| `PUT /v1/uploads/{uploadId}/chunks/{offset}` | One `application/octet-stream` chunk | Status with the new committed offset |
| `POST /v1/uploads/{uploadId}/complete` | None | Completed status after SHA-256 verification |
| `DELETE /v1/uploads/{uploadId}` | None | Cancelled status |

Create metadata uses the JSON fields `requestId`, `fileName`, `size`, and `sha256`. IDs are unpadded Base64URL encodings of 16 random bytes. SHA-256 is 64 lowercase hexadecimal characters. File names are single Windows-safe names without path separators.

The maximum file size is 8 GiB. The server selects a chunk size of 1, 2, or 4 MiB. Every chunk must match the current `committedOffset` and expected length. The client can query status after a conflict or a lost response to determine whether the last chunk committed.

## Status and errors

Status JSON uses camel-case fields. `uploadId`, `state`, `committedOffset`, `chunkSize`, and `fileName` are always present. `fileName` is a string for a completed upload and `null` for other states.

States are `receiving`, `completed`, `cancelled`, and `failed`. The committed offset is durable and either equals the file size or aligns with the negotiated chunk size.

| HTTP status | Error codes |
| --- | --- |
| `400` | `invalid_json`, `invalid_request_id`, `invalid_filename`, `invalid_size`, `invalid_sha256`, `invalid_offset` |
| `401` | `unauthorized` |
| `404` | `upload_not_found` |
| `409` | `upload_in_progress`, `upload_request_conflict`, `offset_conflict`, `upload_state_conflict`, `upload_incomplete`, `upload_completed` |
| `422` | `integrity_check_failed` |
| `507` | `insufficient_storage` |
| `500` | `storage_write_failed` |

## Recovery behavior

Each accepted chunk is flushed before its committed offset is persisted. Startup recovery truncates uncommitted tail bytes to the last persisted offset. Completion verifies the complete SHA-256 and atomically moves the part file into `inbox/`. Repeating create with the same `requestId` and metadata returns the existing upload.

The fixed-token backend tests exercise recovery while reusing the same storage root. Restarting a product pairing host invalidates the previous credential and does not resume its partial uploads. See the [roadmap](../docs/roadmap.md#m1-配对与上传联调进度) for separate Windows, emulator, USB device, and WLAN device verification results.
