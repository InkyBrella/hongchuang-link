using HongChuangLink.App.Services;
using Microsoft.UI.Xaml;
using Windows.Graphics;

namespace HongChuangLink.App;

public sealed partial class MainWindow : Window
{
    private readonly DiagnosticsHostService _diagnostics = new();
    private bool _cleanedUp;

    public MainWindow()
    {
        InitializeComponent();
        AppWindow.Resize(new SizeInt32(1160, 820));
        HostStatusText.Text = _diagnostics.StatusMessage;
        Closed += OnWindowClosed;
    }

    private async void OnWindowClosed(object sender, WindowEventArgs args)
    {
        if (_cleanedUp)
        {
            return;
        }

        _cleanedUp = true;
        args.Handled = true;
        try
        {
            await _diagnostics.DisposeAsync();
        }
        finally
        {
            Close();
        }
    }
}
