using System.Collections.ObjectModel;
using System.Diagnostics;
using ScreenDim.Monitors;

namespace ScreenDim.ViewModels;

public sealed class MainViewModel : ObservableObject, IDisposable
{
    private readonly Func<List<IMonitor>> _enumerate;
    private readonly SemaphoreSlim _reloadLock = new(1, 1);
    private bool _isLoading;
    private bool _detectionFailed;
    private bool _linkAll;

    /// <param name="enumerate">Finds the displays; replaced in tests, which have no display hardware.</param>
    public MainViewModel(Func<List<IMonitor>>? enumerate = null) =>
        _enumerate = enumerate ?? MonitorManager.Enumerate;

    public ObservableCollection<MonitorViewModel> Monitors { get; } = [];

    /// <summary>When on, moving one slider moves every display by the same amount.</summary>
    public bool LinkAll
    {
        get => _linkAll;
        set => SetField(ref _linkAll, value);
    }

    public bool IsLoading
    {
        get => _isLoading;
        private set
        {
            if (SetField(ref _isLoading, value))
                OnStatusChanged();
        }
    }

    public string? StatusText =>
        Monitors.Count > 0 ? null :
        IsLoading ? "Detecting displays…" :
        _detectionFailed ? "Display detection failed.\nRefresh to try again." :
        "No displays with brightness control found.\nMake sure DDC/CI is enabled in your monitor's on-screen menu.";

    public bool HasStatus => StatusText is not null;

    /// <summary>
    /// Detects the displays again. Never throws: it is awaited from async void handlers, where an exception
    /// would close the app. If detection fails, the current monitors are kept.
    /// </summary>
    public async Task ReloadAsync()
    {
        await _reloadLock.WaitAsync();
        try
        {
            IsLoading = true;
            var loaded = await Task.Run(() => _enumerate()
                .Select(m => (
                    Monitor: m,
                    Brightness: ReadOrDefault(m, m.GetBrightness),
                    Hdr: ReadOrDefault(m, () => m.Hdr?.GetState() ?? default)))
                .ToList());
            _detectionFailed = false;

            var previous = Monitors.ToList();
            Monitors.Clear();

            foreach (var (monitor, brightness, hdr) in loaded)
            {
                var vm = new MonitorViewModel(monitor, brightness ?? 50, hdr);
                vm.UserChanged += OnUserChanged;
                Monitors.Add(vm);
            }

            // Last, so that a failing dispose cannot leave the new monitors out of the list.
            foreach (var old in previous)
            {
                old.UserChanged -= OnUserChanged;
                old.Dispose();
            }
        }
        catch (Exception ex)
        {
            _detectionFailed = true;
            Trace.TraceError($"Detecting displays failed: {ex}");
        }
        finally
        {
            IsLoading = false;
            OnStatusChanged();
            _reloadLock.Release();
        }
    }

    // A monitor that fails its first read is still listed, and must not take the others down with it.
    private static T? ReadOrDefault<T>(IMonitor monitor, Func<T> read)
    {
        try
        {
            return read();
        }
        catch (Exception ex)
        {
            Trace.TraceError($"Reading the state of {monitor.Name} failed: {ex}");
            return default;
        }
    }

    public Task RefreshBrightnessAsync() =>
        Task.WhenAll(Monitors.ToList().Select(m => m.RefreshAsync()));

    private void OnUserChanged(MonitorViewModel source, double delta)
    {
        if (!LinkAll)
            return;
        foreach (var monitor in Monitors)
        {
            if (monitor != source)
                monitor.ApplyLinkedDelta(delta);
        }
    }

    private void OnStatusChanged()
    {
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(HasStatus));
    }

    public void Dispose()
    {
        foreach (var monitor in Monitors)
            monitor.Dispose();
        Monitors.Clear();
    }
}
