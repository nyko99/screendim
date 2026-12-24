using System.Diagnostics;
using ScreenDim.Monitors;

namespace ScreenDim.ViewModels;

public sealed class MonitorViewModel : ObservableObject, IDisposable
{
    private readonly IMonitor _monitor;
    private readonly object _writeGate = new();
    private double _brightness;
    private int _pendingWrite = -1;
    private bool _writing;
    private bool _isHdrSupported;
    private bool _isHdrEnabled;
    private bool _isSwitchingHdr;

    public MonitorViewModel(IMonitor monitor, int brightness, HdrState hdr)
    {
        _monitor = monitor;
        _brightness = brightness;
        _isHdrSupported = hdr.IsSupported;
        _isHdrEnabled = hdr.IsEnabled;
    }

    /// <summary>Raised when the user moves this slider; the argument is the change in percent.</summary>
    public event Action<MonitorViewModel, double>? UserChanged;

    public string Name => _monitor.Name;

    public bool IsPrimary => _monitor.IsPrimary;

    public double Brightness
    {
        get => _brightness;
        set
        {
            if (!CanAdjustBrightness)
                return;
            var delta = Apply(value);
            if (delta != 0)
                UserChanged?.Invoke(this, delta);
        }
    }

    public bool IsHdrSupported
    {
        get => _isHdrSupported;
        private set => SetField(ref _isHdrSupported, value);
    }

    public bool IsHdrEnabled
    {
        get => _isHdrEnabled;
        set
        {
            if (_isSwitchingHdr || !UpdateHdrEnabled(value))
                return;
            _ = SwitchHdrAsync(value);
        }
    }

    /// <summary>Monitors ignore DDC/CI brightness in HDR mode, so the slider is locked while HDR is on.</summary>
    public bool CanAdjustBrightness => !_isHdrEnabled;

    /// <summary>False while an HDR mode change is in progress (it takes a second or two).</summary>
    public bool CanSwitchHdr => !_isSwitchingHdr;

    /// <summary>Moves this monitor along with another one in "link all" mode.</summary>
    public void ApplyLinkedDelta(double delta)
    {
        if (CanAdjustBrightness)
            Apply(_brightness + delta);
    }

    /// <summary>Re-reads the hardware value, e.g. after it was changed with the monitor's own buttons.</summary>
    public async Task RefreshAsync()
    {
        if (_monitor.Hdr is { } hdr && !_isSwitchingHdr)
        {
            var state = await Task.Run(hdr.GetState);
            if (!_isSwitchingHdr)
            {
                IsHdrSupported = state.IsSupported;
                UpdateHdrEnabled(state.IsEnabled);
            }
        }

        var value = await Task.Run(_monitor.GetBrightness);
        lock (_writeGate)
        {
            if (_writing || _pendingWrite >= 0)
                return;
        }
        if (value is int v)
            SetField(ref _brightness, v, nameof(Brightness));
    }

    private async Task SwitchHdrAsync(bool enable)
    {
        if (_monitor.Hdr is not { } hdr)
            return;

        _isSwitchingHdr = true;
        OnPropertyChanged(nameof(CanSwitchHdr));
        try
        {
            var state = await Task.Run(() =>
            {
                hdr.SetEnabled(enable);
                return hdr.GetState();
            });
            // Reflect what Windows actually did (the switch can be refused, e.g. by battery policy).
            IsHdrSupported = state.IsSupported;
            UpdateHdrEnabled(state.IsEnabled);
        }
        finally
        {
            _isSwitchingHdr = false;
            OnPropertyChanged(nameof(CanSwitchHdr));
        }
    }

    private bool UpdateHdrEnabled(bool enabled)
    {
        if (!SetField(ref _isHdrEnabled, enabled, nameof(IsHdrEnabled)))
            return false;
        OnPropertyChanged(nameof(CanAdjustBrightness));
        return true;
    }

    private double Apply(double value)
    {
        value = Math.Round(Math.Clamp(value, 0, 100));
        var delta = value - _brightness;
        if (delta == 0)
            return 0;

        _brightness = value;
        OnPropertyChanged(nameof(Brightness));
        QueueWrite((int)value);
        return delta;
    }

    // DDC/CI writes take tens of milliseconds. While dragging, only the latest value is sent
    // so the monitor never lags behind the slider.
    private void QueueWrite(int value)
    {
        lock (_writeGate)
        {
            _pendingWrite = value;
            if (_writing)
                return;
            _writing = true;
        }

        Task.Run(() =>
        {
            while (true)
            {
                int next;
                lock (_writeGate)
                {
                    if (_pendingWrite < 0)
                    {
                        _writing = false;
                        return;
                    }
                    next = _pendingWrite;
                    _pendingWrite = -1;
                }
                try
                {
                    _monitor.SetBrightness(next);
                }
                catch (Exception ex)
                {
                    // Keep the loop alive: leaving it here would keep _writing set and block all later writes.
                    Trace.TraceError($"Setting brightness of {Name} failed: {ex}");
                }
            }
        });
    }

    public void Dispose() => _monitor.Dispose();
}
