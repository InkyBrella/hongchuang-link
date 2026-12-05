using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics;
using Windows.System;

namespace HongChuangLink.App;

public sealed partial class ScreenShareWindow : Window
{
    private readonly Action<string>? _onStopCommand;
    private bool _isLandscape;
    private bool _stopInvoked;

    public string CurrentState { get; private set; } = "connecting";

    public ScreenShareWindow(string deviceName = "Mate 60 Pro（演示机）", Action<string>? onStopCommand = null)
    {
        InitializeComponent();
        ApplyBrandIcons();
        _onStopCommand = onStopCommand;
        DeviceTitleText.Text = deviceName;
        AppWindow.Resize(new SizeInt32(860, 680));
        Closed += OnWindowClosed;
        ApplyState("connecting", null);
    }

    private void ApplyBrandIcons()
    {
        try
        {
            var icoPath = Path.Combine(AppContext.BaseDirectory, "Assets", "app_icon.ico");
            if (File.Exists(icoPath))
            {
                AppWindow.SetIcon(icoPath);
            }

            var pngPath = Path.Combine(AppContext.BaseDirectory, "Assets", "app_icon.png");
            if (File.Exists(pngPath))
            {
                BrandLogoImage.Source = new BitmapImage(new Uri(pngPath));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or COMException or ArgumentException)
        {
            // Keep screen-share window startup resilient if local icon assets are unavailable or locked.
        }
    }

    public void ApplyState(string state, string? customReason)
    {
        CurrentState = state;
        if (state == "streaming")
        {
            VideoStageViewbox.Visibility = Visibility.Visible;
            PlaceholderPanel.Visibility = Visibility.Collapsed;
            WaitingRing.IsActive = false;
            StateBadgeText.Text = "共享中";
            StopShareButton.IsEnabled = true;
            UpdateOrientationVisual();
            return;
        }

        // 非 streaming 状态一律清空/隐藏画面容器，不留历史帧
        VideoStageViewbox.Visibility = Visibility.Collapsed;
        PlaceholderPanel.Visibility = Visibility.Visible;

        if (state == "connecting")
        {
            WaitingRing.IsActive = true;
            WaitingRing.Visibility = Visibility.Visible;
            StateBadgeText.Text = "等待首帧";
            PlaceholderTitleText.Text = "正在等待手机首帧画面…";
            PlaceholderHintText.Text = customReason ?? "手机已同意投屏，首帧到达后自动按原始比例显示。";
            StopShareButton.IsEnabled = true;
        }
        else if (state == "failed")
        {
            WaitingRing.IsActive = false;
            WaitingRing.Visibility = Visibility.Collapsed;
            StateBadgeText.Text = "连接中断";
            PlaceholderTitleText.Text = "投屏已中断，画面已清空";
            PlaceholderHintText.Text = customReason ?? "H.264 解码异常或局域网媒体连接断开，请在手机端重新发起共享。";
            StopShareButton.IsEnabled = false;
        }
        else
        {
            WaitingRing.IsActive = false;
            WaitingRing.Visibility = Visibility.Collapsed;
            StateBadgeText.Text = "已结束";
            PlaceholderTitleText.Text = "屏幕共享已结束，历史画面已清除";
            PlaceholderHintText.Text = customReason ?? "本次单向无声投屏会话已关闭，再次投屏需在手机端重新确认授权。";
            StopShareButton.IsEnabled = false;
        }
    }

    public void ToggleOrientation()
    {
        _isLandscape = !_isLandscape;
        if (CurrentState != "streaming")
        {
            ApplyState("streaming", null);
            return;
        }

        UpdateOrientationVisual();
    }

    public void SetFullScreen(bool enable)
    {
        if (enable)
        {
            AppWindow.SetPresenter(AppWindowPresenterKind.FullScreen);
            FullScreenButton.Content = "退出全屏 (Esc)";
        }
        else
        {
            AppWindow.SetPresenter(AppWindowPresenterKind.Overlapped);
            FullScreenButton.Content = "全屏 (Esc 退出)";
        }
    }

    private void UpdateOrientationVisual()
    {
        if (_isLandscape)
        {
            SyntheticFrameBorder.Width = 640;
            SyntheticFrameBorder.Height = 360;
            FrameSpecText.Text = "1280 × 720 · 横屏旋转适配 · 30 fps · 单向无声";
        }
        else
        {
            SyntheticFrameBorder.Width = 360;
            SyntheticFrameBorder.Height = 640;
            FrameSpecText.Text = "720 × 1280 · 竖屏 · 30 fps · 单向无声";
        }
    }

    private void OnToggleFullScreenClick(object sender, RoutedEventArgs e)
    {
        var isFull = AppWindow.Presenter.Kind == AppWindowPresenterKind.FullScreen;
        SetFullScreen(!isFull);
    }

    private void OnEscapeInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (AppWindow.Presenter.Kind == AppWindowPresenterKind.FullScreen)
        {
            SetFullScreen(false);
            args.Handled = true;
        }
    }

    private void OnRootKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape && AppWindow.Presenter.Kind == AppWindowPresenterKind.FullScreen)
        {
            SetFullScreen(false);
            e.Handled = true;
        }
    }

    private void OnStopShareClick(object sender, RoutedEventArgs e)
    {
        InvokeStopOnce("已在电脑端主动结束共享");
        ApplyState("stopped", "你已在 Windows 端停止屏幕共享，画面已立即清空。");
    }

    private void OnSimConnectingClick(object sender, RoutedEventArgs e) => ApplyState("connecting", null);

    private void OnSimStreamingClick(object sender, RoutedEventArgs e) => ApplyState("streaming", null);

    private void OnSimRotateClick(object sender, RoutedEventArgs e) => ToggleOrientation();

    private void OnSimFailedClick(object sender, RoutedEventArgs e) =>
        ApplyState("failed", "模拟媒体流断开或解码器重置失败，画面已清空。");

    private void OnWindowClosed(object sender, WindowEventArgs args)
    {
        VideoStageViewbox.Visibility = Visibility.Collapsed;
        InvokeStopOnce("投屏窗口已关闭");
    }

    private void InvokeStopOnce(string reason)
    {
        if (_stopInvoked)
        {
            return;
        }

        _stopInvoked = true;
        _onStopCommand?.Invoke(reason);
    }
}
