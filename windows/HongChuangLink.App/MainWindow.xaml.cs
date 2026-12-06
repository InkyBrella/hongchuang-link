using System.Diagnostics;
using System.Runtime.InteropServices;
using HongChuangLink.App.Dialogs;
using HongChuangLink.App.Models;
using HongChuangLink.App.Services;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.System;
using Windows.UI;
using WinRT.Interop;

namespace HongChuangLink.App;

public sealed partial class MainWindow : Window
{
    private readonly DiagnosticsHostService _diagnostics = new();
    private readonly string _receiveRoot = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "HongChuangLink");
    private List<NotificationSourceRecord> _notificationSources = [];
    private ScreenShareWindow? _screenShareWindow;
    private bool _isClosingCleanedUp;
    private bool _pairDialogOpen;
    private string? _pendingShareFilePath;
    private string _pendingShareFileName = string.Empty;
    private long _pendingShareFileSize;
    private bool _shareBusy;
    private bool _hadActiveShareLastRefresh;
    private string _reverseShareNotice = string.Empty;
    private bool _reverseShareNoticeIsError;

    public MainWindow()
    {
        InitializeComponent();
        ApplyBrandIcons();
        AppWindow.Resize(new SizeInt32(1160, 820));

        var candidates = DiagnosticsHostService.GetCandidateIpv4Addresses();
        NetworkInterfaceComboBox.ItemsSource = candidates;
        NetworkInterfaceComboBox.SelectedIndex = candidates.Count > 1 ? 1 : 0;

        PcNameTextBox.Text = Environment.MachineName;
        SaveFolderTextBox.Text = Path.Combine(_receiveRoot, "inbox");

        _notificationSources = [.. NotificationDefaults.CreateDefault()];
        RenderNotifications();

        Closed += OnMainWindowClosed;
        MainNavView.SelectedItem = NavDevicesItem;
        RefreshReceivedFiles();
        RefreshProbeUi();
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
            // Keep window startup resilient if local icon assets are unavailable or locked.
        }
    }

    public void SelectNavSection(string tag)
    {
        DevicesSection.Visibility = tag == "devices" ? Visibility.Visible : Visibility.Collapsed;
        TransfersSection.Visibility = tag == "transfers" ? Visibility.Visible : Visibility.Collapsed;
        InboxSection.Visibility = tag == "inbox" ? Visibility.Visible : Visibility.Collapsed;
        SettingsSection.Visibility = tag == "settings" ? Visibility.Visible : Visibility.Collapsed;
        if (tag == "inbox")
        {
            RefreshReceivedFiles();
        }
        else if (tag == "transfers")
        {
            RefreshReceivedFiles();
            RefreshReverseShareUi();
        }
        else if (tag == "devices")
        {
            RefreshReverseShareUi();
        }
    }

    private void RenderNotifications()
    {
        OwnNotificationsHost.Children.Clear();
        ExperimentalSourcesHost.Children.Clear();

        foreach (var src in _notificationSources)
        {
            var row = new Grid { ColumnSpacing = 12, Padding = new Thickness(0, 4, 0, 4) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var labels = new StackPanel { Spacing = 2 };
            labels.Children.Add(new TextBlock { Text = src.Name, FontWeight = Microsoft.UI.Text.FontWeights.Medium });
            labels.Children.Add(new TextBlock { Text = src.StatusHint, FontSize = 12, Foreground = SecondaryTextBrush() });
            row.Children.Add(labels);

            var toggle = new ToggleSwitch
            {
                IsOn = src.IsEnabled,
                IsEnabled = src.CanToggle,
                OffContent = "关闭",
                OnContent = "开启",
            };
            Grid.SetColumn(toggle, 1);
            row.Children.Add(toggle);

            if (src.Id.StartsWith("win-", StringComparison.Ordinal))
            {
                ExperimentalSourcesHost.Children.Add(row);
            }
            else
            {
                OwnNotificationsHost.Children.Add(row);
            }
        }
    }

    private static bool TryCopyTextToClipboard(string text, out string errorReason)
    {
        errorReason = string.Empty;
        if (string.IsNullOrEmpty(text))
        {
            errorReason = "内容为空";
            return false;
        }

        for (var attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                var pkg = new DataPackage();
                pkg.SetText(text);
                Clipboard.SetContent(pkg);
                return true;
            }
            catch (COMException ex)
            {
                errorReason = $"剪贴板正忙 0x{ex.HResult:X8}";
                Thread.Sleep(40);
            }
            catch (Exception ex)
            {
                errorReason = ex.Message;
                return false;
            }
        }

        return false;
    }

    private void RefreshProbeUi()
    {
        ProbeStatusText.Text = _diagnostics.StatusMessage;
        ProbeCaTextBox.Text = _diagnostics.CaDerBase64;
        ProbePinTextBox.Text = _diagnostics.ServerPublicKeyPin;
        StartProbeButton.IsEnabled = !_diagnostics.IsRunning && !_shareBusy;
        StopProbeButton.IsEnabled = _diagnostics.IsRunning && !_shareBusy;
        StopSessionQuickButton.IsEnabled = _diagnostics.IsRunning && !_shareBusy;
        CheckProbeHealthButton.IsEnabled = _diagnostics.IsRunning && !_shareBusy;
        ProbeStateBadgeText.Text = _diagnostics.IsRunning ? $"运行中 ({_diagnostics.EndpointText})" : "未运行";

        var paired = _diagnostics.IsRunning && _diagnostics.Pairing is { IsPaired: true };

        if (!_diagnostics.IsRunning)
        {
            PairingSessionSummaryText.Text = "当前连接会话：未启动（点击「生成配对二维码」即可开启收发会话）";
            ScenarioBannerText.Text = "未启动连接会话 · 点击「配对二维码」开始连接鸿蒙手机";
        }
        else if (_diagnostics.Pairing is null)
        {
            PairingSessionSummaryText.Text = $"当前连接会话：仅诊断探针运行中（{_diagnostics.EndpointText}），如需配对收发请先点击「停止连接会话」。";
            ScenarioBannerText.Text = $"开发诊断探针运行中（{_diagnostics.EndpointText}）";
        }
        else if (paired)
        {
            PairingSessionSummaryText.Text = $"当前连接会话：已配对鸿蒙手机（{_diagnostics.EndpointText}），可双向收发文件。";
            ScenarioBannerText.Text = $"已配对鸿蒙手机（{_diagnostics.EndpointText}）· 可双向收发文件";
        }
        else
        {
            PairingSessionSummaryText.Text = $"当前连接会话：已监听 {_diagnostics.EndpointText}，等待鸿蒙手机扫码确认配对。";
            ScenarioBannerText.Text = $"监听中（{_diagnostics.EndpointText}）· 等待鸿蒙手机扫码确认";
        }

        if (paired)
        {
            PairedPhoneBadgeBorder.Background = BrushOf(0x1E, 0x8E, 0x3E);
            PairedPhoneBadgeText.Foreground = new SolidColorBrush(Colors.White);
            PairedPhoneBadgeText.Text = "已连接会话";
            PairedPhoneDetailText.Text = $"已配对鸿蒙手机（{_diagnostics.EndpointText}）。点击「停止连接会话」可撤销当前配对凭证。";
        }
        else
        {
            PairedPhoneBadgeBorder.Background = BrushOf(0x6B, 0x72, 0x80);
            PairedPhoneBadgeText.Foreground = new SolidColorBrush(Colors.White);
            PairedPhoneBadgeText.Text = "未配对";
            PairedPhoneDetailText.Text = "尚未配对鸿蒙手机。点击「配对二维码」用手机扫码确认后即可双向收发文件。";
        }

        RefreshReverseShareUi();
    }

    private void RefreshReverseShareUi()
    {
        var paired = _diagnostics.IsRunning && _diagnostics.Pairing is { IsPaired: true };
        var backendSupported = ReverseShareBridge.IsBackendSupported;
        var shareStatus = backendSupported ? ReverseShareBridge.GetStatus(_diagnostics) : ReverseShareSnapshot.Unsupported;

        if (_hadActiveShareLastRefresh && !shareStatus.IsActive && !_shareBusy && string.IsNullOrEmpty(_reverseShareNotice))
        {
            _reverseShareNotice = paired
                ? "当前活动分享已结束或因源文件变化自动失效。"
                : "连接会话已停止，原文件分享已关闭。";
            _reverseShareNoticeIsError = !paired;
        }
        _hadActiveShareLastRefresh = shareStatus.IsActive;

        ReverseShareBusyRing.IsActive = _shareBusy;
        ReverseShareBusyRing.Visibility = _shareBusy ? Visibility.Visible : Visibility.Collapsed;

        PickShareFileButton.IsEnabled = !_shareBusy;
        RefreshShareStatusButton.IsEnabled = !_shareBusy;

        var hasPending = !string.IsNullOrEmpty(_pendingShareFilePath);
        PendingSharePanel.Visibility = hasPending ? Visibility.Visible : Visibility.Collapsed;
        if (hasPending)
        {
            PendingShareTitleText.Text = $"待确认文件：{_pendingShareFileName}";
            PendingShareMetaText.Text = $"文件大小：{FormatFileSize(_pendingShareFileSize)}（{_pendingShareFileSize:N0} 字节）";
            PendingShareReplaceHintText.Visibility = shareStatus.IsActive ? Visibility.Visible : Visibility.Collapsed;
            ConfirmShareButton.IsEnabled = !_shareBusy;
            ClearPendingShareButton.IsEnabled = !_shareBusy;
        }

        ActiveSharePanel.Visibility = shareStatus.IsActive ? Visibility.Visible : Visibility.Collapsed;
        TransfersCancelShareButton.Visibility = shareStatus.IsActive ? Visibility.Visible : Visibility.Collapsed;
        TransfersCancelShareButton.IsEnabled = shareStatus.IsActive && !_shareBusy;

        if (shareStatus.IsActive)
        {
            var sizeVal = shareStatus.Size ?? 0L;
            var chunkVal = shareStatus.ChunkSize ?? 0;
            ActiveShareFileNameText.Text = $"正在分享：{shareStatus.FileName}";
            ActiveShareMetaText.Text = $"大小：{FormatFileSize(sizeVal)}（{sizeVal:N0} 字节）  ·  分块大小：{FormatFileSize(chunkVal)}";
            ActiveShareShaText.Text = $"SHA-256：{shareStatus.Sha256}";
            CancelShareButton.IsEnabled = !_shareBusy;
            TransfersReverseShareSummaryText.Text =
                $"正在分享「{shareStatus.FileName}」（{FormatFileSize(sizeVal)}，{sizeVal:N0} 字节），等待已配对鸿蒙手机查找并下载。";
        }
        else if (!backendSupported)
        {
            TransfersReverseShareSummaryText.Text = hasPending
                ? $"已选定待确认文件「{_pendingShareFileName}」（{FormatFileSize(_pendingShareFileSize)}）；当前分支尚未合入后端反向分享服务，未发布局域网分享。"
                : "当前分支尚未合入后端反向分享接口（PublishShareAsync），可先验证选文件与确认交互。";
        }
        else if (!paired)
        {
            TransfersReverseShareSummaryText.Text = "当前尚未配对鸿蒙手机。配对后可从电脑选择单文件分享至手机下载。";
        }
        else
        {
            TransfersReverseShareSummaryText.Text = hasPending
                ? $"已选定待确认文件「{_pendingShareFileName}」（{FormatFileSize(_pendingShareFileSize)}），尚未确认发布。"
                : "已配对鸿蒙手机，当前暂无生效中的电脑文件分享。";
        }

        // Top badge state
        if (_shareBusy)
        {
            SetShareBadge("处理中…", BrushOf(0x0A, 0x59, 0xF7), new SolidColorBrush(Colors.White));
        }
        else if (shareStatus.IsActive)
        {
            SetShareBadge("分享生效中 · 等待手机下载", BrushOf(0x1E, 0x8E, 0x3E), new SolidColorBrush(Colors.White));
        }
        else if (!backendSupported)
        {
            SetShareBadge("后端接口待合入", BrushOf(0xD9, 0x77, 0x06), new SolidColorBrush(Colors.White));
        }
        else if (!paired)
        {
            SetShareBadge("未配对", BrushOf(0x6B, 0x72, 0x80), new SolidColorBrush(Colors.White));
        }
        else if (hasPending)
        {
            SetShareBadge("已配对 · 待确认分享", BrushOf(0x0A, 0x59, 0xF7), new SolidColorBrush(Colors.White));
        }
        else
        {
            SetShareBadge("已配对 · 待选文件", BrushOf(0x25, 0x63, 0xEB), new SolidColorBrush(Colors.White));
        }

        // Status message text
        if (!string.IsNullOrEmpty(_reverseShareNotice))
        {
            ReverseShareStatusText.Text = _reverseShareNotice;
            ReverseShareStatusText.Foreground = _reverseShareNoticeIsError
                ? BrushOf(0xFF, 0x6B, 0x6B)
                : SecondaryTextBrush();
        }
        else if (shareStatus.IsActive)
        {
            ReverseShareStatusText.Text = "分享已就绪。请在已配对的鸿蒙手机进入「接收电脑分享」，点击「查找 Windows 分享」查看并下载。";
            ReverseShareStatusText.Foreground = SecondaryTextBrush();
        }
        else if (!backendSupported)
        {
            ReverseShareStatusText.Text = "提示：当前分支尚未合入 DiagnosticsHostService 反向分享接口；可验证本地选文件、确认与清除流程，不会伪造局域网分享成功状态。";
            ReverseShareStatusText.Foreground = SecondaryTextBrush();
        }
        else if (!paired)
        {
            ReverseShareStatusText.Text = "当前未配对鸿蒙手机。请先点击上方「生成配对二维码」并在手机端扫码确认，然后再确认分享文件。";
            ReverseShareStatusText.Foreground = SecondaryTextBrush();
        }
        else
        {
            ReverseShareStatusText.Text = "已与鸿蒙手机建立当前会话配对。点击「选择文件…」挑选一个要发往手机的文件。";
            ReverseShareStatusText.Foreground = SecondaryTextBrush();
        }
    }

    private void SetShareBadge(string text, SolidColorBrush bg, SolidColorBrush fg)
    {
        ReverseShareBadgeBorder.Background = bg;
        ReverseShareBadgeText.Text = text;
        ReverseShareBadgeText.Foreground = fg;
    }

    private static string FormatFileSize(long bytes)
    {
        if (bytes < 1024)
        {
            return $"{bytes} B";
        }

        if (bytes < 1024 * 1024)
        {
            return $"{bytes / 1024.0:F1} KB";
        }

        if (bytes < 1024L * 1024 * 1024)
        {
            return $"{bytes / (1024.0 * 1024.0):F2} MB";
        }

        return $"{bytes / (1024.0 * 1024.0 * 1024.0):F2} GB";
    }

    private async void OnPickShareFileClick(object sender, RoutedEventArgs e)
    {
        if (_shareBusy || _isClosingCleanedUp)
        {
            return;
        }

        _shareBusy = true;
        RefreshProbeUi();
        try
        {
            var picker = new FileOpenPicker
            {
                ViewMode = PickerViewMode.List,
                SuggestedStartLocation = PickerLocationId.Downloads,
            };
            picker.FileTypeFilter.Add("*");
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));

            var picked = await picker.PickSingleFileAsync();
            if (picked is null || string.IsNullOrWhiteSpace(picked.Path))
            {
                return;
            }

            var info = new FileInfo(picked.Path);
            if (!info.Exists)
            {
                _reverseShareNotice = "所选文件不存在或无法访问，请重新选择。";
                _reverseShareNoticeIsError = true;
                return;
            }

            const long maxBytes = 8L * 1024 * 1024 * 1024;
            if (info.Length > maxBytes)
            {
                _reverseShareNotice = "所选文件超过 8 GiB 协议上限，请选择不超过 8 GiB 的单个文件。";
                _reverseShareNoticeIsError = true;
                return;
            }

            _pendingShareFilePath = info.FullName;
            _pendingShareFileName = info.Name;
            _pendingShareFileSize = info.Length;
            _reverseShareNotice = "已选定文件，请核对文件名和大小后点击「确认分享」。";
            _reverseShareNoticeIsError = false;
        }
        catch (Exception ex)
        {
            _reverseShareNotice = $"打开文件选择器失败：{ex.Message}";
            _reverseShareNoticeIsError = true;
        }
        finally
        {
            _shareBusy = false;
            RefreshProbeUi();
        }
    }

    private async void OnConfirmShareClick(object sender, RoutedEventArgs e)
    {
        if (_shareBusy || _isClosingCleanedUp || string.IsNullOrEmpty(_pendingShareFilePath))
        {
            return;
        }

        if (!_diagnostics.IsRunning || _diagnostics.Pairing is null)
        {
            _reverseShareNotice = "尚未开启配对连接会话。请先点击「生成配对二维码」与鸿蒙手机完成配对后再确认分享。";
            _reverseShareNoticeIsError = true;
            RefreshReverseShareUi();
            return;
        }

        if (!_diagnostics.Pairing.IsPaired)
        {
            _reverseShareNotice = "当前尚未完成鸿蒙手机配对。请先点击「生成配对二维码」由手机扫码确认配对，再点击「确认分享」。";
            _reverseShareNoticeIsError = true;
            RefreshReverseShareUi();
            return;
        }

        if (!ReverseShareBridge.IsBackendSupported)
        {
            _reverseShareNotice = "当前分支尚未合入 DiagnosticsHostService 反向传输接口（PublishShareAsync），仅完成本地文件选择与确认交互验证，未发布真实局域网分享。";
            _reverseShareNoticeIsError = true;
            RefreshReverseShareUi();
            return;
        }

        var selectedPath = _pendingShareFilePath;
        _shareBusy = true;
        _reverseShareNotice = "正在读取文件并计算 SHA-256 校验值，请稍候…";
        _reverseShareNoticeIsError = false;
        RefreshProbeUi();
        try
        {
            var status = await ReverseShareBridge.PublishAsync(_diagnostics, selectedPath);
            if (status.IsActive)
            {
                _pendingShareFilePath = null;
                _pendingShareFileName = string.Empty;
                _pendingShareFileSize = 0;
                _reverseShareNotice = $"「{status.FileName}」已发布分享，等待已配对手机查找并下载。";
                _reverseShareNoticeIsError = false;
            }
            else
            {
                _reverseShareNotice = "未能建立活动分享，请检查所选文件后重试。";
                _reverseShareNoticeIsError = true;
            }
        }
        catch (Exception ex)
        {
            _reverseShareNotice = $"无法发布文件分享：{ex.Message}";
            _reverseShareNoticeIsError = true;
        }
        finally
        {
            _shareBusy = false;
            RefreshProbeUi();
        }
    }

    private void OnClearPendingShareClick(object sender, RoutedEventArgs e)
    {
        if (_shareBusy)
        {
            return;
        }

        _pendingShareFilePath = null;
        _pendingShareFileName = string.Empty;
        _pendingShareFileSize = 0;
        _reverseShareNotice = "已清除待确认的所选文件。";
        _reverseShareNoticeIsError = false;
        RefreshReverseShareUi();
    }

    private async void OnCancelShareClick(object sender, RoutedEventArgs e)
    {
        if (_shareBusy || _isClosingCleanedUp)
        {
            return;
        }

        _shareBusy = true;
        _reverseShareNotice = "正在取消当前分享…";
        _reverseShareNoticeIsError = false;
        RefreshProbeUi();
        try
        {
            await ReverseShareBridge.CancelAsync(_diagnostics);
            _hadActiveShareLastRefresh = false;
            _reverseShareNotice = "已取消当前文件分享，旧分享已失效，手机端无法继续下载。";
            _reverseShareNoticeIsError = false;
        }
        catch (Exception ex)
        {
            _reverseShareNotice = $"取消分享时出现异常：{ex.Message}";
            _reverseShareNoticeIsError = true;
        }
        finally
        {
            _shareBusy = false;
            RefreshProbeUi();
        }
    }

    private void OnRefreshShareStatusClick(object sender, RoutedEventArgs e)
    {
        if (_shareBusy)
        {
            return;
        }

        _reverseShareNotice = string.Empty;
        _reverseShareNoticeIsError = false;
        RefreshProbeUi();
    }

    private void OnGoToShareWorkspaceClick(object sender, RoutedEventArgs e)
    {
        MainNavView.SelectedItem = NavDevicesItem;
    }

    private void OnGoToInboxClick(object sender, RoutedEventArgs e)
    {
        MainNavView.SelectedItem = NavInboxItem;
    }

    private async void OnStartProbeClick(object sender, RoutedEventArgs e)
    {
        var ip = NetworkInterfaceComboBox.SelectedItem as string ?? "127.0.0.1";
        if (!int.TryParse(ProbePortTextBox.Text.Trim(), out var port))
        {
            ProbeStatusText.Text = "请输入 1–65535 之间的数字端口。";
            return;
        }

        StartProbeButton.IsEnabled = false;
        await _diagnostics.StartAsync(ip, port);
        RefreshProbeUi();
    }

    private async void OnStopProbeClick(object sender, RoutedEventArgs e)
    {
        if (_shareBusy)
        {
            return;
        }

        StopProbeButton.IsEnabled = false;
        StopSessionQuickButton.IsEnabled = false;
        await _diagnostics.StopHostAsync();
        _hadActiveShareLastRefresh = false;
        _reverseShareNotice = "连接会话已停止，配对凭证与当前文件分享已一并关闭。";
        _reverseShareNoticeIsError = false;
        RefreshProbeUi();
    }

    private async void OnCheckProbeHealthClick(object sender, RoutedEventArgs e)
    {
        CheckProbeHealthButton.IsEnabled = false;
        var res = await _diagnostics.VerifyHealthAsync();
        ProbeStatusText.Text = res;
        CheckProbeHealthButton.IsEnabled = _diagnostics.IsRunning;
    }

    private void OnCopyProbeCaClick(object sender, RoutedEventArgs e)
    {
        if (TryCopyTextToClipboard(ProbeCaTextBox.Text, out var err))
        {
            ProbeStatusText.Text = "已复制临时 CA 到剪贴板。";
        }
        else
        {
            ProbeStatusText.Text = $"未能写入剪贴板（{err}），可直接从文本框全选复制。";
        }
    }

    private void OnCopyProbePinClick(object sender, RoutedEventArgs e)
    {
        if (TryCopyTextToClipboard(ProbePinTextBox.Text, out var err))
        {
            ProbeStatusText.Text = "已复制服务器公钥 PIN 到剪贴板。";
        }
        else
        {
            ProbeStatusText.Text = $"未能写入剪贴板（{err}），可直接从文本框全选复制。";
        }
    }

    private async void OnOpenPairQrClick(object sender, RoutedEventArgs e)
    {
        if (RootLayout.XamlRoot is null || _pairDialogOpen || _isClosingCleanedUp)
        {
            return;
        }

        _pairDialogOpen = true;
        MainNavView.SelectedItem = NavDevicesItem;
        try
        {
            if (_diagnostics.IsRunning && _diagnostics.Pairing is null)
            {
                ProbeStatusText.Text = "请先停止诊断宿主，再开启文件接收会话。";
                return;
            }

            if (!_diagnostics.IsRunning)
            {
                var ip = NetworkInterfaceComboBox.SelectedItem as string ?? "127.0.0.1";
                if (!int.TryParse(ProbePortTextBox.Text.Trim(), out var port))
                {
                    ProbeStatusText.Text = "请输入 1–65535 之间的数字端口。";
                    return;
                }

                StartProbeButton.IsEnabled = false;
                await _diagnostics.StartAsync(ip, port, _receiveRoot);
                RefreshProbeUi();
            }

            if (_isClosingCleanedUp || _diagnostics.Pairing is not { } pairing)
            {
                return;
            }
            if (pairing.IsPaired)
            {
                ProbeStatusText.Text = "当前会话已配对一台手机。要更换设备，请停止接收并重新生成配对码。";
                return;
            }

            var pcName = string.IsNullOrWhiteSpace(PcNameTextBox.Text) ? Environment.MachineName : PcNameTextBox.Text.Trim();
            var dialog = PairingQrDialogBuilder.Create(RootLayout.XamlRoot, pcName, _diagnostics, pairing);
            await dialog.ShowAsync();
            if (pairing.IsPaired && _diagnostics.Pairing == pairing)
            {
                ProbeStatusText.Text = $"手机已配对，正在接收：{_diagnostics.EndpointText}";
                _reverseShareNotice = string.Empty;
                _reverseShareNoticeIsError = false;
            }
            RefreshProbeUi();
        }
        finally
        {
            _pairDialogOpen = false;
        }
    }

    private void OnOpenScreenShareWindowClick(object sender, RoutedEventArgs e)
    {
        if (_screenShareWindow is null)
        {
            var devName = _diagnostics.IsRunning && _diagnostics.Pairing is { IsPaired: true }
                ? "已配对鸿蒙手机"
                : "待连接鸿蒙手机";
            _screenShareWindow = new ScreenShareWindow(devName, reason =>
            {
                DispatcherQueue.TryEnqueue(() =>
                {
                    ScenarioBannerText.Text = $"投屏会话已结束：{reason}（画面已清空）。";
                });
                _screenShareWindow = null;
            });
        }

        _screenShareWindow.Activate();
    }

    private void OnNavSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItem is NavigationViewItem { Tag: string tag })
        {
            SelectNavSection(tag);
        }
    }

    private async void OnOpenSaveFolderClick(object sender, RoutedEventArgs e)
    {
        var dir = SaveFolderTextBox.Text;
        Directory.CreateDirectory(dir);
        await Launcher.LaunchFolderPathAsync(dir);
    }

    private void OnRefreshReceivedFilesClick(object sender, RoutedEventArgs e) => RefreshReceivedFiles();

    private void RefreshReceivedFiles()
    {
        FileInfo[] files;
        try
        {
            var inbox = new DirectoryInfo(Path.Combine(_receiveRoot, "inbox"));
            files = inbox.Exists
                ? inbox.EnumerateFiles().OrderByDescending(file => file.LastWriteTimeUtc).Take(50).ToArray()
                : Array.Empty<FileInfo>();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            files = Array.Empty<FileInfo>();
        }

        var summary = files.Length == 0
            ? "接收目录暂无文件。配对后从鸿蒙手机发送的文件将保存在此处。"
            : $"共展示最近 {files.Length} 个已接收文件";
        ReceivedFilesStatus.Text = summary;
        TransfersInboxSummaryText.Text = summary;

        ReceivedFilesCardsHost.Children.Clear();
        if (files.Length == 0)
        {
            var empty = CreateCardBorder();
            empty.Child = new TextBlock
            {
                Text = summary,
                FontSize = 13,
                Foreground = SecondaryTextBrush(),
                TextWrapping = TextWrapping.Wrap,
            };
            ReceivedFilesCardsHost.Children.Add(empty);
            return;
        }

        foreach (var file in files)
        {
            ReceivedFilesCardsHost.Children.Add(CreateReceivedFileCard(file));
        }
    }

    private Border CreateReceivedFileCard(FileInfo file)
    {
        var card = CreateCardBorder();
        var grid = new Grid { ColumnSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var info = new StackPanel { Spacing = 6 };
        var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        head.Children.Add(CreateBadge("文件", BrushOf(0x0A, 0x59, 0xF7), new SolidColorBrush(Colors.White)));
        var name = new TextBlock
        {
            Text = file.Name,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxLines = 1,
            VerticalAlignment = VerticalAlignment.Center,
        };
        ToolTipService.SetToolTip(name, file.Name);
        head.Children.Add(name);
        info.Children.Add(head);

        info.Children.Add(new TextBlock
        {
            Text = $"{FormatFileSize(file.Length)}（{file.Length:N0} 字节） · {file.LastWriteTime:yyyy-MM-dd HH:mm:ss}",
            FontSize = 12,
            Foreground = SecondaryTextBrush(),
        });

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        var openFileButton = new Button { Content = "打开文件" };
        var fullPath = file.FullName;
        openFileButton.Click += (_, _) => OpenReceivedFile(fullPath);
        actions.Children.Add(openFileButton);

        var openFolderButton = new Button { Content = "打开目录" };
        openFolderButton.Click += OnOpenSaveFolderClick;
        actions.Children.Add(openFolderButton);

        grid.Children.Add(info);
        Grid.SetColumn(actions, 1);
        grid.Children.Add(actions);
        card.Child = grid;
        return card;
    }

    private async void OpenReceivedFile(string path)
    {
        try
        {
            var file = await StorageFile.GetFileFromPathAsync(path);
            if (await Launcher.LaunchFileAsync(file))
            {
                return;
            }
        }
        catch (Exception ex) when (ex is FileNotFoundException or UnauthorizedAccessException or ArgumentException or COMException)
        {
        }

        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or FileNotFoundException)
        {
        }
    }

    private void OnExperimentalNotifyToggled(object sender, RoutedEventArgs e)
    {
        ExperimentalSourcesHost.Visibility = ExperimentalWinNotifySwitch.IsOn ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnNavShortcut1(KeyboardAccelerator s, KeyboardAcceleratorInvokedEventArgs a) { MainNavView.SelectedItem = NavDevicesItem; a.Handled = true; }
    private void OnNavShortcut2(KeyboardAccelerator s, KeyboardAcceleratorInvokedEventArgs a) { MainNavView.SelectedItem = NavTransfersItem; a.Handled = true; }
    private void OnNavShortcut3(KeyboardAccelerator s, KeyboardAcceleratorInvokedEventArgs a) { MainNavView.SelectedItem = NavInboxItem; a.Handled = true; }
    private void OnNavShortcut4(KeyboardAccelerator s, KeyboardAcceleratorInvokedEventArgs a) { MainNavView.SelectedItem = NavSettingsItem; a.Handled = true; }

    private async void OnMainWindowClosed(object sender, WindowEventArgs args)
    {
        if (_isClosingCleanedUp)
        {
            return;
        }

        _isClosingCleanedUp = true;
        args.Handled = true;
        try
        {
            _screenShareWindow?.Close();
            _screenShareWindow = null;
            await _diagnostics.DisposeAsync();
        }
        finally
        {
            Close();
        }
    }

    private static Border CreateCardBorder() => new()
    {
        Background = Application.Current.Resources["CardBackgroundFillColorDefaultBrush"] as Brush,
        CornerRadius = new CornerRadius(10),
        BorderBrush = Application.Current.Resources["CardStrokeColorDefaultBrush"] as Brush,
        BorderThickness = new Thickness(1),
        Padding = new Thickness(16),
    };

    private static Brush SecondaryTextBrush() =>
        Application.Current.Resources["TextFillColorSecondaryBrush"] as Brush
        ?? new SolidColorBrush(Color.FromArgb(255, 150, 160, 175));

    private static Border CreateBadge(string text, SolidColorBrush bg, SolidColorBrush fg) => new()
    {
        Background = bg,
        CornerRadius = new CornerRadius(4),
        Padding = new Thickness(8, 2, 8, 2),
        VerticalAlignment = VerticalAlignment.Center,
        Child = new TextBlock { Text = text, FontSize = 11, Foreground = fg },
    };

    private static SolidColorBrush BrushOf(byte r, byte g, byte b) =>
        new(Color.FromArgb(255, r, g, b));
}
