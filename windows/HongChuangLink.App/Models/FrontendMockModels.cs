namespace HongChuangLink.App.Models;

public sealed record DeviceRecord(string Id, string DisplayName, string Endpoint, bool Online, string StatusText, string LastSeen, string FailureHint);

public sealed record TransferRecord(string Id, string FileName, string DirectionLabel, string DeviceName, string SizeText, double Progress, string PhaseText, string StatusCode, string ErrorHint, bool CanCancel, bool CanRetry);

public sealed record InboxRecord(string Id, string Category, string Title, string PreviewText, string FromDevice, string ArrivedAt, string SessionExpiryHint, string ActionTarget);

public sealed record NotificationSourceRecord(string Id, string Name, string StatusHint, bool IsEnabled, bool CanToggle);

public sealed record ScenarioSnapshot(string Key, string Label, string BannerMessage, IReadOnlyList<DeviceRecord> Devices, IReadOnlyList<TransferRecord> Transfers, IReadOnlyList<InboxRecord> InboxItems, IReadOnlyList<NotificationSourceRecord> NotificationSources);

public static class FrontendMockCatalog
{
    private const string DemoDevice = "Mate 60 Pro（演示机）";

    public static IReadOnlyList<ScenarioSnapshot> AllScenarios { get; } =
    [
        Build("ready"),
        Build("empty"),
        Build("offline"),
        Build("permissionDenied"),
        Build("failed"),
    ];

    public static ScenarioSnapshot Build(string key) => key switch
    {
        "empty" => BuildEmpty(),
        "offline" => BuildOffline(),
        "permissionDenied" => BuildPermissionDenied(),
        "failed" => BuildFailed(),
        _ => BuildReady(),
    };

    private static ScenarioSnapshot BuildReady() => new(
        "ready", "正常演示", "设备在线，传输与收件箱数据为合成演示内容。",
        [new DeviceRecord("mate60", DemoDevice, "192.168.1.42:9527", true, "在线 · 可接收", "刚刚", "")],
        [
            new TransferRecord("t-transfer", "会议纪要.pdf", "发送", DemoDevice, "2.4 MB", 0.62, "传输中", "transferring", "", true, false),
            new TransferRecord("t-verify", "现场照片.zip", "接收", DemoDevice, "18.6 MB", 0.98, "正在校验 SHA-256", "verifying", "", false, false),
            new TransferRecord("t-done", "演示视频.mp4", "接收", DemoDevice, "64.0 MB", 1.0, "已完成", "completed", "", false, false),
        ],
        [
            new InboxRecord("i-code", "文本", "验证码", "842910（合成测试码）", DemoDevice, "刚刚", "会话内有效 · 剩余 25 分钟", "copy"),
            new InboxRecord("i-link", "链接", "华为开发者联盟", "https://developer.huawei.com/", DemoDevice, "2 分钟前", "", "open"),
            new InboxRecord("i-image", "图片", "现场照片", "3 张图片 · 已压缩", DemoDevice, "5 分钟前", "", "preview"),
            new InboxRecord("i-file", "文件", "需求说明.pdf", "PDF · 1.8 MB", DemoDevice, "8 分钟前", "", "save"),
        ],
        [
            new NotificationSourceRecord("transfer", "文件到达与完成提醒", "已启用（本地通知）", true, true),
            new NotificationSourceRecord("screenshare", "投屏连接与结束提醒", "已启用（本地通知）", true, true),
            new NotificationSourceRecord("win-calendar", "Windows 日历摘要转发（实验）", "已授权 · 仅同步应用名与到达提示", true, true),
        ]);

    private static ScenarioSnapshot BuildEmpty() => new(
        "empty", "未配对", "尚未配对设备，点击「生成配对二维码」开始连接。",
        [], [], [], []);

    private static ScenarioSnapshot BuildOffline() => new(
        "offline", "设备离线", "手机已离线，传输已暂停，网络恢复后将自动续传。",
        [new DeviceRecord("mate60", DemoDevice, "192.168.1.42:9527", false, "离线", "3 分钟前", "手机与电脑不在同一 Wi-Fi。")],
        [new TransferRecord("t-wait", "季度报表.xlsx", "发送", DemoDevice, "3.1 MB", 0.35, "等待网络恢复后继续传输", "waitingNetwork", "手机离线，传输已暂停。", true, false)],
        [new InboxRecord("i-cache", "文件", "历史收件.pdf", "PDF · 900 KB · 已缓存", DemoDevice, "10 分钟前", "", "save")],
        [new NotificationSourceRecord("notification", "系统通知", "已授权", true, true)]);

    private static ScenarioSnapshot BuildPermissionDenied() => new(
        "permissionDenied", "权限受限", "Windows 系统通知监听权限未授予，通知扩展不可用；收件箱、配对与文件传输仍可正常使用。",
        [new DeviceRecord("mate60", DemoDevice, "192.168.1.42:9527", true, "在线 · 可接收", "刚刚", "")],
        [new TransferRecord("t-done", "项目计划.docx", "接收", DemoDevice, "1.2 MB", 1.0, "已完成", "completed", "", false, false)],
        [new InboxRecord("i-text", "文本", "收件文本", "合成待复制纯文本（点击复制才写入系统剪贴板）", DemoDevice, "1 分钟前", "会话内有效 · 剩余 25 分钟", "copy")],
        [
            new NotificationSourceRecord("transfer", "文件到达与完成提醒", "系统通知已关闭 · 收件箱仍正常更新", false, false),
            new NotificationSourceRecord("win-calendar", "Windows 日历摘要转发（实验）", "未授权 · 需在系统隐私设置开启通知访问", false, false),
        ]);

    private static ScenarioSnapshot BuildFailed() => new(
        "failed", "失败示例", "部分传输失败，请检查校验结果或磁盘空间后重试。",
        [new DeviceRecord("mate60", DemoDevice, "192.168.1.42:9527", true, "在线 · 可接收", "刚刚", "")],
        [
            new TransferRecord("t-checksum", "合同扫描件.pdf", "接收", DemoDevice, "5.6 MB", 1.0, "校验失败", "checksumMismatch", "SHA-256 校验不一致，文件可能已损坏。", false, true),
            new TransferRecord("t-disk", "离线地图包.zip", "接收", DemoDevice, "1.8 GB", 0.73, "写入失败", "diskFull", "磁盘空间不足，无法写入接收文件。", false, true),
            new TransferRecord("t-long", "2026年第三季度华东区域客户拜访记录与现场照片归档最终确认版本（请勿删除）.tar.gz", "发送", DemoDevice, "920 MB", 0.12, "传输失败", "failed", "文件名过长，已自动截断展示。", false, true),
        ],
        [new InboxRecord("i-note", "文本", "错误提示", "合成失败场景收件箱仍可查看", DemoDevice, "刚刚", "", "copy")],
        [new NotificationSourceRecord("notification", "系统通知", "已授权", true, true)]);

    public static bool[,] BuildSyntheticQrMatrix(string seed, int size = 21)
    {
        if (size < 21) size = 21;

        var matrix = new bool[size, size];
        var state = 2166136261u;
        foreach (var ch in seed)
        {
            state ^= ch;
            state *= 16777619u;
        }

        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                state ^= (uint)(x * 73856093) ^ (uint)(y * 19349663);
                state = (state << 13) | (state >> 19);
                matrix[y, x] = (state & 1u) == 1u;
            }
        }

        DrawFinder(matrix, 0, 0);
        DrawFinder(matrix, size - 7, 0);
        DrawFinder(matrix, 0, size - 7);
        return matrix;
    }

    private static void DrawFinder(bool[,] matrix, int originX, int originY)
    {
        for (var y = 0; y < 7; y++)
        {
            for (var x = 0; x < 7; x++)
            {
                var border = x is 0 or 6 || y is 0 or 6;
                var core = x is >= 2 and <= 4 && y is >= 2 and <= 4;
                matrix[originY + y, originX + x] = border || core;
            }
        }
    }
}
