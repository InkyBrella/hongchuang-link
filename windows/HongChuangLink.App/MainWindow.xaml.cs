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
using Windows.System;
using Windows.UI;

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
        StartProbeButton.IsEnabled = !_diagnostics.IsRunning;
        StopProbeButton.IsEnabled = _diagnostics.IsRunning;
        CheckProbeHealthButton.IsEnabled = _diagnostics.IsRunning;
        ProbeStateBadgeText.Text = _diagnostics.IsRunning ? $"运行中 ({_diagnostics.EndpointText})" : "未运行";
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
        StopProbeButton.IsEnabled = false;
        await _diagnostics.StopHostAsync();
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
            }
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
