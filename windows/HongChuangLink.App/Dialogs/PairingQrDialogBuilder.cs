using System;
using HongChuangLink.App.Models;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace HongChuangLink.App.Dialogs;

public static class PairingQrDialogBuilder
{
    private const int QrSize = 21;
    private const int ValiditySeconds = 120;

    public static ContentDialog Create(XamlRoot xamlRoot, string pcDisplayName, string endpointText)
    {
        var seed = Guid.NewGuid().ToString("N");
        var remainingSeconds = ValiditySeconds;
        var expired = false;

        var infoText = new TextBlock
        {
            Text = $"电脑名称：{pcDisplayName}\n监听端点：{endpointText}\n该二维码为一次性短时令牌，过期后需刷新重新生成。",
            TextWrapping = TextWrapping.Wrap,
        };

        var qrGrid = new Grid { Width = 220, Height = 220 };
        for (var i = 0; i < QrSize; i++)
        {
            qrGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            qrGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        }

        var overlayText = new TextBlock
        {
            Text = "二维码已过期，请点击刷新", Foreground = new SolidColorBrush(Colors.White),
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var overlay = new Border
        {
            Background = new SolidColorBrush(Colors.DarkRed), Opacity = 0.88,
            Visibility = Visibility.Collapsed, Child = overlayText,
        };
        var qrStack = new Grid();
        qrStack.Children.Add(qrGrid);
        qrStack.Children.Add(overlay);

        var qrFrame = new Border
        {
            Background = new SolidColorBrush(Colors.White), Padding = new Thickness(12),
            HorizontalAlignment = HorizontalAlignment.Center, Child = qrStack,
        };
        var countdownText = new TextBlock { TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        var statusText = new TextBlock
        {
            Text = "等待鸿蒙手机扫码并确认电脑身份…", TextWrapping = TextWrapping.Wrap,
            HorizontalAlignment = HorizontalAlignment.Center,
        };

        var refreshButton = new Button { Content = "刷新二维码" };
        var expireButton = new Button { Content = "模拟过期（M0 验收）" };
        var buttonPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Center, Children = { refreshButton, expireButton },
        };

        var content = new StackPanel
        {
            Spacing = 12, Children = { infoText, qrFrame, countdownText, statusText, buttonPanel },
        };

        void UpdateQr()
        {
            qrGrid.Children.Clear();
            var matrix = FrontendMockCatalog.BuildSyntheticQrMatrix(seed, QrSize);
            for (var y = 0; y < QrSize; y++)
            {
                for (var x = 0; x < QrSize; x++)
                {
                    var cell = new Border { Background = new SolidColorBrush(matrix[y, x] ? Colors.Black : Colors.White) };
                    Grid.SetRow(cell, y);
                    Grid.SetColumn(cell, x);
                    qrGrid.Children.Add(cell);
                }
            }
        }

        void UpdateState()
        {
            countdownText.Text = expired ? "二维码已过期" : $"有效期剩余 {remainingSeconds} 秒";
            overlay.Visibility = expired ? Visibility.Visible : Visibility.Collapsed;
            qrGrid.Opacity = expired ? 0.35 : 1.0;
        }

        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) =>
        {
            if (expired) return;
            remainingSeconds--;
            if (remainingSeconds <= 0)
            {
                remainingSeconds = 0;
                expired = true;
            }
            UpdateState();
        };

        refreshButton.Click += (_, _) =>
        {
            seed = Guid.NewGuid().ToString("N");
            remainingSeconds = ValiditySeconds;
            expired = false;
            UpdateQr();
            UpdateState();
        };
        expireButton.Click += (_, _) =>
        {
            remainingSeconds = 0;
            expired = true;
            UpdateState();
        };

        var dialog = new ContentDialog
        {
            XamlRoot = xamlRoot, Title = "配对二维码（一次性短时令牌）",
            CloseButtonText = "关闭", Content = content,
        };

        dialog.Closed += (_, _) => timer.Stop();
        UpdateQr();
        UpdateState();
        timer.Start();
        return dialog;
    }
}
