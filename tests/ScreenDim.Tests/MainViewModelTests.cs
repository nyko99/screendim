using System.Runtime.InteropServices;
using ScreenDim.Monitors;
using ScreenDim.ViewModels;

namespace ScreenDim.Tests;

public class MainViewModelTests
{
    private Func<List<IMonitor>> _enumerate = () => [];

    private MainViewModel Create() => new(() => _enumerate());

    [Fact]
    public async Task Failed_detection_does_not_throw_and_a_later_reload_works()
    {
        using var vm = Create();
        _enumerate = () => throw new COMException("WMI is not ready");

        await vm.ReloadAsync();

        Assert.False(vm.IsLoading);
        Assert.Empty(vm.Monitors);

        _enumerate = () => [new StubMonitor("A")];
        // Times out instead of hanging if the failed reload kept the lock.
        await vm.ReloadAsync().WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal("A", Assert.Single(vm.Monitors).Name);
        Assert.False(vm.HasStatus);
    }

    [Fact]
    public async Task Failed_detection_keeps_the_existing_monitors()
    {
        using var vm = Create();
        var monitor = new StubMonitor("A");
        _enumerate = () => [monitor];
        await vm.ReloadAsync();
        var before = Assert.Single(vm.Monitors);

        _enumerate = () => throw new UnauthorizedAccessException();
        await vm.ReloadAsync();

        Assert.Same(before, Assert.Single(vm.Monitors));
        Assert.False(monitor.IsDisposed);
        Assert.False(vm.IsLoading);
        Assert.False(vm.HasStatus);
    }

    [Fact]
    public async Task Status_tells_a_failed_detection_from_an_empty_one()
    {
        using var vm = Create();
        _enumerate = () => throw new COMException("WMI is not ready");
        // What the UI last heard about, not just what the property would return now.
        string? shown = null;
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.StatusText))
                shown = vm.StatusText;
        };

        await vm.ReloadAsync();
        Assert.Contains("failed", shown);
        Assert.DoesNotContain("DDC/CI", shown);

        _enumerate = () => [];
        await vm.ReloadAsync();
        Assert.DoesNotContain("failed", shown);
        Assert.Contains("DDC/CI", shown);
    }

    [Fact]
    public async Task A_monitor_that_fails_its_first_read_does_not_discard_the_others()
    {
        using var vm = Create();
        var brightnessFails = new StubMonitor("A") { ReadBrightness = () => throw new COMException() };
        var hdrFails = new StubMonitor("B") { ReadBrightness = () => 30, ReadHdr = () => throw new COMException() };
        var works = new StubMonitor("C") { ReadBrightness = () => 70 };
        _enumerate = () => [brightnessFails, hdrFails, works];

        await vm.ReloadAsync();

        Assert.Equal(["A", "B", "C"], vm.Monitors.Select(m => m.Name));
        // 50 is the fallback for an unknown brightness; a failed HDR read must not lose the brightness.
        Assert.Equal([50.0, 30.0, 70.0], vm.Monitors.Select(m => m.Brightness));
        Assert.False(brightnessFails.IsDisposed);
    }

    [Fact]
    public async Task Successful_reload_replaces_and_disposes_the_old_monitors()
    {
        using var vm = Create();
        var old = new StubMonitor("Old");
        var current = new StubMonitor("New");
        _enumerate = () => [old];
        await vm.ReloadAsync();

        _enumerate = () => [current];
        await vm.ReloadAsync();

        Assert.Equal("New", Assert.Single(vm.Monitors).Name);
        Assert.True(old.IsDisposed);
        Assert.False(current.IsDisposed);
    }

    /// <summary>Unlike <see cref="FakeMonitor"/>, its reads can throw and it records being disposed.</summary>
    private sealed class StubMonitor(string name) : IMonitor
    {
        public string Name => name;
        public string DeviceName => @"\\.\DISPLAY1";
        public bool IsPrimary => false;
        public HdrControl? Hdr => ReadHdr();

        public Func<HdrControl?> ReadHdr { get; init; } = () => null;
        public Func<int?> ReadBrightness { get; init; } = () => 50;
        public bool IsDisposed { get; private set; }

        public int? GetBrightness() => ReadBrightness();

        public bool SetBrightness(int percent) => true;

        public void Dispose() => IsDisposed = true;
    }
}
