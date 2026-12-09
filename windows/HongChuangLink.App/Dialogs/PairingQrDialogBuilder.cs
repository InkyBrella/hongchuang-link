using HongChuangLink.App.Services;
using HongChuangLink.Host;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using QRCoder;
using Windows.Storage.Streams;

namespace HongChuangLink.App.Dialogs;

public static class PairingQrDialogBuilder
{
    public static ContentDialog Create(XamlRoot xamlRoot, string pcDisplayName, DiagnosticsHostService host,
        PairingSession pairing)
    {
        var qr = new Image { Width = 340, Height = 340 };
        var status = new TextBlock { TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap };
        var refresh = new Button { Content = "刷新二维码", HorizontalAlignment = HorizontalAlignment.Center };
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        var issuedAt = 0L;
        var closed = false;

        void UpdateStatus()
        {
            var remaining = PairingSession.InvitationLifetime - TimeProvider.System.GetElapsedTime(issuedAt);
            var sessionGone = host.Pairing != pairing;
            var singlePaired = pairing.IsPaired && !pairing.AllowsMultipleDevices;
            if (sessionGone || singlePaired || remaining <= TimeSpan.Zero)
            {
                qr.Source = null;
                status.Text = sessionGone ? "接收会话已停止" :
                    singlePaired ? "已配对，可在手机上选择文件并发送。" : "二维码已过期";
                refresh.IsEnabled = host.Pairing == pairing && !singlePaired;
                timer.Stop();
                return;
            }

            status.Text = pairing.IsPaired
                ? $"已配对一台手机 · 可继续扫码连接第二台 · 剩余 {Math.Ceiling(remaining.TotalSeconds):0} 秒"
                : $"等待手机确认 · 剩余 {Math.Ceiling(remaining.TotalSeconds):0} 秒";
        }

        async Task IssueAsync()
        {
            refresh.IsEnabled = false;
            qr.Source = null;
            var payload = host.Pairing == pairing
                ? pairing.Issue(host.EndpointText, host.CaDerBase64, host.ServerPublicKeyPin) : null;
            if (payload is null)
            {
                UpdateStatus();
                return;
            }

            issuedAt = TimeProvider.System.GetTimestamp();
            try
            {
                using var generator = new QRCodeGenerator();
                using var code = generator.CreateQrCode(payload, QRCodeGenerator.ECCLevel.M);
                using var png = new PngByteQRCode(code);
                using var stream = new InMemoryRandomAccessStream();
                using (var writer = new DataWriter(stream.GetOutputStreamAt(0)))
                {
                    writer.WriteBytes(png.GetGraphic(8));
                    await writer.StoreAsync();
                }

                stream.Seek(0);
                var bitmap = new BitmapImage();
                await bitmap.SetSourceAsync(stream);
                if (closed)
                {
                    return;
                }

                qr.Source = bitmap;
                refresh.IsEnabled = true;
                timer.Start();
                UpdateStatus();
            }
            catch (Exception)
            {
                pairing.CloseInvitation();
                timer.Stop();
                status.Text = "无法生成二维码，请重试。";
                refresh.IsEnabled = host.Pairing == pairing && (!pairing.IsPaired || pairing.AllowsMultipleDevices);
            }
        }

        timer.Tick += (_, _) => UpdateStatus();
        refresh.Click += async (_, _) => await IssueAsync();
        var dialog = new ContentDialog
        {
            XamlRoot = xamlRoot,
            Title = "配对二维码",
            CloseButtonText = "关闭",
            Content = new StackPanel
            {
                Spacing = 10,
                Children =
                {
                    new TextBlock { Text = $"{pcDisplayName}\n{host.EndpointText}", TextWrapping = TextWrapping.Wrap },
                    qr,
                    status,
                    refresh
                }
            }
        };

        dialog.Opened += async (_, _) => await IssueAsync();
        dialog.Closed += (_, _) =>
        {
            closed = true;
            timer.Stop();
            pairing.CloseInvitation();
        };
        return dialog;
    }
}
