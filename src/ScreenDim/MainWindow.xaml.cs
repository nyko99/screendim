using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ScreenDim.ViewModels;

namespace ScreenDim;

/// <summary>
/// Tray flyout. Opens next to the notification area and hides when it loses focus.
/// </summary>
public partial class MainWindow : Window
{
    private const int WheelStep = 2;

    private readonly MainViewModel _viewModel;
    private DateTime _lastHidden = DateTime.MinValue;
    private bool _allowClose;

    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        DataContext = _viewModel = viewModel;
    }

    public void Toggle()
    {
        if (IsVisible)
        {
            HideFlyout();
            return;
        }

        // Clicking the tray icon while open first deactivates (hides) the flyout;
        // don't immediately reopen it on the same click.
        if ((DateTime.UtcNow - _lastHidden).TotalMilliseconds < 300)
            return;

        ShowFlyout();
    }

    private void ShowFlyout()
    {
        Opacity = 0;
        Show();
        UpdateLayout();
        PositionNearTray();
        Opacity = 1;
        Activate();
        _ = _viewModel.RefreshBrightnessAsync();
    }

    private void HideFlyout()
    {
        _lastHidden = DateTime.UtcNow;
        Hide();
    }

    private void PositionNearTray()
    {
        // WorkArea is in DIPs and excludes the taskbar, so this lands next to it on any edge.
        var area = SystemParameters.WorkArea;
        Left = area.Left > 0 ? area.Left : area.Right - ActualWidth;
        Top = area.Top > 0 ? area.Top : area.Bottom - ActualHeight;
    }

    private void Window_Deactivated(object? sender, EventArgs e) => HideFlyout();

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
            HideFlyout();
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await _viewModel.ReloadAsync();

    private void Slider_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is Slider { DataContext: MonitorViewModel monitor })
        {
            monitor.Brightness += Math.Sign(e.Delta) * WheelStep;
            e.Handled = true;
        }
    }

    /// <summary>Call before shutting down; otherwise closing the window only hides it.</summary>
    public void AllowClose() => _allowClose = true;

    protected override void OnClosing(CancelEventArgs e)
    {
        // Alt+F4 should only hide the flyout; the app exits from the tray menu.
        if (!_allowClose)
        {
            e.Cancel = true;
            HideFlyout();
        }
        base.OnClosing(e);
    }
}
