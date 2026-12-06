namespace HongChuangLink.App.Models;

public sealed record NotificationSourceRecord(string Id, string Name, string StatusHint, bool IsEnabled, bool CanToggle);

public static class NotificationDefaults
{
    public static IReadOnlyList<NotificationSourceRecord> CreateDefault() =>
    [
        new NotificationSourceRecord("transfer", "文件到达与完成提醒", "接收或分享状态变化时提示", true, true),
        new NotificationSourceRecord("screenshare", "投屏连接与结束提醒", "屏幕共享会话状态提醒", true, true),
        new NotificationSourceRecord("win-calendar", "Windows 日历摘要转发（实验）", "需在系统隐私设置授予通知访问权限", false, true),
    ];
}
