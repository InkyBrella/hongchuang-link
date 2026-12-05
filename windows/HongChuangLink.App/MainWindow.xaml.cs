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
    private List<DeviceRecord> _devices = [];
    private List<TransferRecord> _transfers = [];
    private List<InboxRecord> _inboxItems = [];
    private List<NotificationSourceRecord> _notificationSources = [];
    private string _inboxFilter = "全部";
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

        SaveFolderTextBox.Text = Path.Combine(_receiveRoot, "inbox");

        foreach (var snap in FrontendMockCatalog.AllScenarios)
        {
            ScenarioComboBox.Items.Add(new ComboBoxItem { Content = snap.Label, Tag = snap.Key });
        }

        Closed += OnMainWindowClosed;
        ScenarioComboBox.SelectedIndex = 0;
        MainNavView.SelectedItem = NavDevicesItem;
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
        else if (tag is "devices" or "transfers")
        {
            RefreshReverseShareUi();
        }
    }

    public void ApplyScenario(string key)
    {
        var snap = FrontendMockCatalog.Build(key);
        ScenarioBannerText.Text = snap.BannerMessage;
        _devices = [.. snap.Devices];
        _transfers = [.. snap.Transfers];
        _inboxItems = [.. snap.InboxItems];
        _notificationSources = [.. snap.NotificationSources];
        InboxActionFeedbackBorder.Visibility = Visibility.Collapsed;

        RenderDevices();
        RenderTransfers();
        RenderInbox();
        RenderNotifications();
    }

    private void RenderDevices()
    {
        DevicesListHost.Children.Clear();
        if (_devices.Count == 0)
        {
            var emptyCard = CreateCardBorder();
            var stack = new StackPanel { Spacing = 10, HorizontalAlignment = HorizontalAlignment.Left };
            stack.Children.Add(new TextBlock
            {
                Text = "尚未配对任何鸿蒙手机",
                FontSize = 17,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            });
            stack.Children.Add(new TextBlock
            {
                Text = "在同一局域网内点击「显示配对二维码」，用鸿蒙手机扫描一次性短时配对码并确认本机身份。",
                FontSize = 13,
                Foreground = SecondaryTextBrush(),
                TextWrapping = TextWrapping.Wrap,
            });
            var pairBtn = new Button
            {
                Content = "显示配对二维码",
                Style = Application.Current.Resources["AccentButtonStyle"] as Style,
            };
            pairBtn.Click += OnOpenPairQrClick;
            stack.Children.Add(pairBtn);
            emptyCard.Child = stack;
            DevicesListHost.Children.Add(emptyCard);
            return;
        }

        foreach (var dev in _devices)
        {
            var card = CreateCardBorder();
            var root = new Grid { ColumnSpacing = 12 };
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var info = new StackPanel { Spacing = 6 };
            var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            header.Children.Add(new TextBlock
            {
                Text = dev.DisplayName,
                FontSize = 16,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            });
            header.Children.Add(CreateBadge(
                dev.StatusText,
                dev.Online ? BrushOf(0x1E, 0x8E, 0x3E) : BrushOf(0xD9, 0x30, 0x25),
                new SolidColorBrush(Colors.White)));
            info.Children.Add(header);

            info.Children.Add(new TextBlock
            {
                Text = $"设备端点：{dev.Endpoint}    最近活跃：{dev.LastSeen}",
                FontSize = 12,
                Foreground = SecondaryTextBrush(),
            });

            if (!string.IsNullOrWhiteSpace(dev.FailureHint))
            {
                info.Children.Add(new TextBlock
                {
                    Text = $"{dev.FailureHint} 可重新生成配对码更新地址。",
                    FontSize = 12,
                    Foreground = BrushOf(0xFF, 0x6B, 0x6B),
                    TextWrapping = TextWrapping.Wrap,
                });
            }

            var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
            if (!dev.Online)
            {
                var updateBtn = new Button { Content = "扫码更新地址" };
                updateBtn.Click += OnOpenPairQrClick;
                actions.Children.Add(updateBtn);
            }

            var unpairBtn = new Button { Content = "解除配对" };
            var targetId = dev.Id;
            unpairBtn.Click += (_, _) =>
            {
                _devices.RemoveAll(d => d.Id == targetId);
                ScenarioBannerText.Text = $"已解除与 {dev.DisplayName} 的配对并撤销凭证（M0 模拟）。";
                RenderDevices();
            };
            actions.Children.Add(unpairBtn);

            root.Children.Add(info);
            Grid.SetColumn(actions, 1);
            root.Children.Add(actions);
            card.Child = root;
            DevicesListHost.Children.Add(card);
        }
    }

    private void RenderTransfers()
    {
        TransfersListHost.Children.Clear();
        if (_transfers.Count == 0)
        {
            var empty = CreateCardBorder();
            empty.Child = new TextBlock
            {
                Text = "当前没有传输任务。配对后可从手机或电脑发起单文件传输与断点续传。",
                Foreground = SecondaryTextBrush(),
            };
            TransfersListHost.Children.Add(empty);
            return;
        }

        foreach (var item in _transfers)
        {
            var card = CreateCardBorder();
            var stack = new StackPanel { Spacing = 8 };

            var top = new Grid { ColumnSpacing = 10 };
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            top.Children.Add(CreateBadge(item.DirectionLabel, BrushOf(0x0A, 0x59, 0xF7), new SolidColorBrush(Colors.White)));
            var titleBlock = new TextBlock
            {
                Text = item.FileName,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxLines = 1,
                VerticalAlignment = VerticalAlignment.Center,
            };
            ToolTipService.SetToolTip(titleBlock, item.FileName);
            Grid.SetColumn(titleBlock, 1);
            top.Children.Add(titleBlock);

            var metaBlock = new TextBlock
            {
                Text = $"{item.DeviceName} · {item.SizeText}",
                FontSize = 12,
                Foreground = SecondaryTextBrush(),
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(metaBlock, 2);
            top.Children.Add(metaBlock);
            stack.Children.Add(top);

            stack.Children.Add(new ProgressBar
            {
                Minimum = 0,
                Maximum = 1.0,
                Value = item.Progress,
                ShowPaused = item.StatusCode == "waitingNetwork",
                ShowError = item.CanRetry,
            });

            var bottom = new Grid { ColumnSpacing = 10 };
            bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var statusPanel = new StackPanel { Spacing = 4 };
            Brush phaseColor = item.StatusCode == "verifying"
                ? BrushOf(0x4C, 0x9A, 0xFF)
                : (item.StatusCode == "waitingNetwork" ? BrushOf(0xF5, 0x9E, 0x0B) : SecondaryTextBrush());
            statusPanel.Children.Add(new TextBlock
            {
                Text = $"{(int)(item.Progress * 100)}% · {item.PhaseText}",
                FontSize = 12,
                FontWeight = item.StatusCode is "verifying" or "waitingNetwork"
                    ? Microsoft.UI.Text.FontWeights.SemiBold
                    : Microsoft.UI.Text.FontWeights.Normal,
                Foreground = phaseColor,
            });
            if (!string.IsNullOrWhiteSpace(item.ErrorHint))
            {
                statusPanel.Children.Add(new TextBlock
                {
                    Text = item.ErrorHint,
                    FontSize = 12,
                    Foreground = BrushOf(0xFF, 0x6B, 0x6B),
                    TextWrapping = TextWrapping.Wrap,
                });
            }
            bottom.Children.Add(statusPanel);

            var btnRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            if (item.CanRetry)
            {
                var retryBtn = new Button { Content = "重试传输" };
                var id = item.Id;
                retryBtn.Click += (_, _) => UpdateTransferState(id, "transferring", "已重新排队续传 · 4.2 MB/s", "", false, true);
                btnRow.Children.Add(retryBtn);
            }

            if (item.CanCancel)
            {
                var cancelBtn = new Button { Content = "取消" };
                var id = item.Id;
                cancelBtn.Click += (_, _) =>
                {
                    cancelBtn.IsEnabled = false;
                    UpdateTransferState(id, "canceled", "已取消", "用户主动取消任务，临时分块已清理。", false, false);
                };
                btnRow.Children.Add(cancelBtn);
            }

            Grid.SetColumn(btnRow, 1);
            bottom.Children.Add(btnRow);
            stack.Children.Add(bottom);

            card.Child = stack;
            TransfersListHost.Children.Add(card);
        }
    }

    private void UpdateTransferState(string id, string code, string phase, string error, bool retry, bool cancel)
    {
        for (var i = 0; i < _transfers.Count; i++)
        {
            if (_transfers[i].Id == id)
            {
                _transfers[i] = _transfers[i] with
                {
                    StatusCode = code,
                    PhaseText = phase,
                    ErrorHint = error,
                    CanRetry = retry,
                    CanCancel = cancel,
                };
            }
        }

        RenderTransfers();
    }

    private void RenderInbox()
    {
        InboxListHost.Children.Clear();
        var filtered = _inboxFilter == "全部"
            ? _inboxItems
            : _inboxItems.Where(x => x.Category == _inboxFilter).ToList();

        if (filtered.Count == 0)
        {
            var empty = CreateCardBorder();
            empty.Child = new TextBlock
            {
                Text = $"当前「{_inboxFilter}」分类下暂无收件记录。",
                Foreground = SecondaryTextBrush(),
            };
            InboxListHost.Children.Add(empty);
            return;
        }

        foreach (var item in filtered)
        {
            var card = CreateCardBorder();
            var grid = new Grid { ColumnSpacing = 12 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var left = new StackPanel { Spacing = 6 };
            var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            head.Children.Add(CreateBadge(item.Category, BrushOf(0x0A, 0x59, 0xF7), new SolidColorBrush(Colors.White)));
            head.Children.Add(new TextBlock
            {
                Text = item.Title,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
            });
            head.Children.Add(new TextBlock
            {
                Text = $"{item.FromDevice} · {item.ArrivedAt}",
                FontSize = 12,
                Foreground = SecondaryTextBrush(),
                VerticalAlignment = VerticalAlignment.Center,
            });
            left.Children.Add(head);

            left.Children.Add(new TextBlock
            {
                Text = item.PreviewText,
                FontSize = 14,
                TextWrapping = TextWrapping.Wrap,
                IsTextSelectionEnabled = true,
            });

            if (!string.IsNullOrWhiteSpace(item.SessionExpiryHint))
            {
                left.Children.Add(new TextBlock
                {
                    Text = item.SessionExpiryHint,
                    FontSize = 11,
                    Foreground = BrushOf(0xF5, 0x9E, 0x0B),
                });
            }

            var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
            if (item.Category is "文本" or "链接")
            {
                var copyBtn = new Button
                {
                    Content = "复制",
                    Style = Application.Current.Resources["AccentButtonStyle"] as Style,
                };
                var textToCopy = item.PreviewText;
                var title = item.Title;
                copyBtn.Click += (_, _) =>
                {
                    if (TryCopyTextToClipboard(textToCopy, out var err))
                    {
                        ShowInboxFeedback($"已将「{title}」显式复制到 Windows 系统剪贴板。", isError: false);
                    }
                    else
                    {
                        ShowInboxFeedback($"暂无法写入系统剪贴板（{err}），请重试或直接选中文本复制。", isError: true);
                    }
                };
                actions.Children.Add(copyBtn);
            }

            if (item.Category == "链接")
            {
                var openUrlBtn = new Button { Content = "打开链接" };
                var url = item.PreviewText;
                openUrlBtn.Click += async (_, _) =>
                {
                    if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
                    {
                        await Launcher.LaunchUriAsync(uri);
                    }
                };
                actions.Children.Add(openUrlBtn);
            }

            if (item.Category is "文件" or "图片")
            {
                var folderBtn = new Button { Content = "打开文件夹" };
                folderBtn.Click += OnOpenSaveFolderClick;
                actions.Children.Add(folderBtn);
            }

            var removeBtn = new Button { Content = "清除" };
            var targetId = item.Id;
            removeBtn.Click += (_, _) =>
            {
                _inboxItems.RemoveAll(x => x.Id == targetId);
                RenderInbox();
            };
            actions.Children.Add(removeBtn);

            grid.Children.Add(left);
            Grid.SetColumn(actions, 1);
            grid.Children.Add(actions);
            card.Child = grid;
            InboxListHost.Children.Add(card);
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

    private void ShowInboxFeedback(string message, bool isError)
    {
        InboxActionFeedbackText.Text = message;
        InboxActionFeedbackText.Foreground = isError ? BrushOf(0xFF, 0x6B, 0x6B) : BrushOf(0x34, 0xD3, 0x99);
        InboxActionFeedbackBorder.Visibility = Visibility.Visible;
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

        if (!_diagnostics.IsRunning)
        {
            PairingSessionSummaryText.Text = "当前连接会话：未启动（点击「生成配对二维码」即可开启收发会话）";
        }
        else if (_diagnostics.Pairing is null)
        {
            PairingSessionSummaryText.Text = $"当前连接会话：仅 M0 诊断探针运行中（{_diagnostics.EndpointText}），如需配对收发请先点击「停止连接会话」。";
        }
        else if (_diagnostics.Pairing.IsPaired)
        {
            PairingSessionSummaryText.Text = $"当前连接会话：已配对鸿蒙手机（{_diagnostics.EndpointText}），可双向收发文件。";
        }
        else
        {
            PairingSessionSummaryText.Text = $"当前连接会话：已监听 {_diagnostics.EndpointText}，等待鸿蒙手机扫码确认配对。";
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
            var devName = _devices.FirstOrDefault()?.DisplayName ?? "Mate 60 Pro（演示机）";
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

    private void OnScenarioSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ScenarioComboBox.SelectedItem is ComboBoxItem { Tag: string key })
        {
            ApplyScenario(key);
        }
    }

    private void OnNavSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItem is NavigationViewItem { Tag: string tag })
        {
            SelectNavSection(tag);
        }
    }

    private void OnInboxFilterClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string cat })
        {
            _inboxFilter = cat;
            RenderInbox();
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
        try
        {
            var inbox = new DirectoryInfo(Path.Combine(_receiveRoot, "inbox"));
            var files = inbox.Exists
                ? inbox.EnumerateFiles().OrderByDescending(file => file.LastWriteTimeUtc).Take(20)
                    .Select(file => $"{file.Name}  ·  {file.Length:N0} B").ToArray()
                : [];
            ReceivedFilesList.ItemsSource = files;
            ReceivedFilesStatus.Text = files.Length == 0 ? "尚未收到文件" : "最近收到的文件（最多 20 项）";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            ReceivedFilesList.ItemsSource = Array.Empty<string>();
            ReceivedFilesStatus.Text = "无法读取接收目录";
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
