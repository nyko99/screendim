using System.Diagnostics;
using ScreenDim.Monitors;

namespace ScreenDim.ViewModels;

public sealed class MonitorViewModel : ObservableObject, IDisposable
{
    private readonly IMonitor _monitor;
    private readonly object _writeGate = new();
    private readonly SynchronizationContext? _uiContext = SynchronizationContext.Current;

    // Guarded by _writeGate.
    private double _brightness;
    private int _lastGood; // Last value the monitor is known to have had.
    private int _changeCount; // Counts slider moves, to detect that a hardware reading is outdated.
    private int _pendingWrite = -1;
    private bool _writing;

    private bool _isHdrSupported;
    private bool _isHdrEnabled;
    private bool _isSwitchingHdr;

    public MonitorViewModel(IMonitor monitor, int brightness, HdrState hdr)
    {
        _monitor = monitor;
        _brightness = brightness;
        _lastGood = brightness;
        _isHdrSupported = hdr.IsSupported;
        _isHdrEnabled = hdr.IsEnabled;
    }

    /// <summary>Raised when the user moves this slider; the argument is the change in percent.</summary>
    public event Action<MonitorViewModel, double>? UserChanged;

    public string Name => _monitor.Name;

    public bool IsPrimary => _monitor.IsPrimary;

    public double Brightness
    {
        get
        {
            lock (_writeGate)
                return _brightness;
        }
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
            Apply(Brightness + delta);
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

        int change;
        lock (_writeGate)
        {
            // A reading taken during a write may be outdated by the time it arrives.
            if (_writing)
                return;
            change = _changeCount;
        }
        if (await Task.Run(_monitor.GetBrightness) is int value)
            ShowActual(value, change);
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
        double delta;
        bool startWriter;
        lock (_writeGate)
        {
            delta = value - _brightness;
            if (delta == 0)
                return 0;

            _brightness = value;
            _changeCount++;
            _pendingWrite = (int)value;
            startWriter = !_writing;
            _writing = true;
        }

        if (startWriter)
            Task.Run(WritePending);
        OnPropertyChanged(nameof(Brightness));
        return delta;
    }

    // DDC/CI writes take tens of milliseconds. While dragging, only the latest value is sent
    // so the monitor never lags behind the slider.
    private void WritePending()
    {
        while (true)
        {
            int next, change;
            lock (_writeGate)
            {
                if (_pendingWrite < 0)
                {
                    _writing = false;
                    return;
                }
                next = _pendingWrite;
                change = _changeCount;
                _pendingWrite = -1;
            }
            // Keep the loop alive: leaving it here would keep _writing set and block all later writes.
            try
            {
                if (_monitor.SetBrightness(next))
                {
                    lock (_writeGate)
                        _lastGood = next;
                    continue;
                }
                Trace.TraceError($"Setting brightness of {Name} failed: the monitor rejected {next}%.");
            }
            catch (Exception ex)
            {
                Trace.TraceError($"Setting brightness of {Name} failed: {ex}");
            }
            try
            {
                RevertFailedWrite(change);
            }
            catch (Exception ex)
            {
                Trace.TraceError($"Reverting the brightness slider of {Name} failed: {ex}");
            }
        }
    }

    /// <summary>Brings the slider back to what the monitor really shows, unless it was moved again.</summary>
    private void RevertFailedWrite(int change)
    {
        lock (_writeGate)
        {
            if (change != _changeCount)
                return;
        }

        int? actual = null;
        try
        {
            actual = _monitor.GetBrightness();
        }
        catch (Exception ex)
        {
            Trace.TraceError($"Reading brightness of {Name} failed: {ex}");
        }

        int value;
        lock (_writeGate)
        {
            // Remember the reading even if the slider has moved on; the next write may fail as well.
            if (actual is int v)
                _lastGood = v;
            value = _lastGood;
        }

        // On the UI thread the slider and _brightness change together, so a drag never sees them differ.
        if (_uiContext is null)
            ShowActual(value, change);
        else
            _uiContext.Post(_ => ShowActual(value, change), null);
    }

    /// <summary>Shows a hardware value without writing it back, unless the slider was moved since <paramref name="change"/>.</summary>
    private void ShowActual(int value, int change)
    {
        lock (_writeGate)
        {
            if (change != _changeCount)
                return;
            _lastGood = value;
            if (_brightness == value)
                return;
            _brightness = value;
        }
        OnPropertyChanged(nameof(Brightness));
    }

    public void Dispose() => _monitor.Dispose();
}
