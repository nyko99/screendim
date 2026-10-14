using System.Collections.ObjectModel;
using ScreenDim.Monitors;

namespace ScreenDim.ViewModels;

public sealed class MainViewModel : ObservableObject, IDisposable
{
    private readonly SemaphoreSlim _reloadLock = new(1, 1);
    private bool _isLoading;
    private bool _linkAll;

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
        "No displays with brightness control found.\nMake sure DDC/CI is enabled in your monitor's on-screen menu.";

    public bool HasStatus => StatusText is not null;

    public async Task ReloadAsync()
    {
        await _reloadLock.WaitAsync();
        try
        {
            IsLoading = true;
            var loaded = await Task.Run(() => MonitorManager.Enumerate()
                .Select(m => (Monitor: m, Brightness: m.GetBrightness(), Hdr: m.Hdr?.GetState() ?? default))
                .ToList());

            foreach (var old in Monitors)
            {
                old.UserChanged -= OnUserChanged;
                old.Dispose();
            }
            Monitors.Clear();

            foreach (var (monitor, brightness, hdr) in loaded)
            {
                var vm = new MonitorViewModel(monitor, brightness ?? 50, hdr);
                vm.UserChanged += OnUserChanged;
                Monitors.Add(vm);
            }
        }
        finally
        {
            IsLoading = false;
            OnStatusChanged();
            _reloadLock.Release();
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
