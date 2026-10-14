using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using ScreenDim.ViewModels;

namespace ScreenDim;

public partial class App : Application
{
    private Mutex? _singleInstance;
    private MainViewModel? _viewModel;
    private MainWindow? _window;
    private TrayIcon? _tray;
    private DispatcherTimer? _reloadTimer;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstance = new Mutex(true, @"Local\ScreenDim.SingleInstance", out var isFirstInstance);
        if (!isFirstInstance)
        {
            Shutdown();
            return;
        }

        _viewModel = new MainViewModel();
        _window = new MainWindow(_viewModel);
        _tray = new TrayIcon(_window.Toggle, ScheduleReload, ExitApp);

        // Re-detect when monitors are plugged in/out or the machine wakes up.
        // Debounced because Windows fires several events per change.
        _reloadTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        _reloadTimer.Tick += async (_, _) =>
        {
            _reloadTimer.Stop();
            await _viewModel.ReloadAsync();
        };
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;

        await _viewModel.ReloadAsync();
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(new Action(ScheduleReload));

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume)
            Dispatcher.BeginInvoke(new Action(ScheduleReload));
    }

    private void ExitApp()
    {
        _window?.AllowClose();
        Shutdown();
    }

    private void ScheduleReload()
    {
        if (_reloadTimer is null)
            return;
        _reloadTimer.Stop();
        _reloadTimer.Start();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        _tray?.Dispose();
        _viewModel?.Dispose();
        _singleInstance?.Dispose();
        base.OnExit(e);
    }
}
