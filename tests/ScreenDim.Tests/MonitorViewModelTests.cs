using System.Runtime.InteropServices;
using ScreenDim.Monitors;
using ScreenDim.ViewModels;

namespace ScreenDim.Tests;

public class MonitorViewModelTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan QuietPeriod = TimeSpan.FromMilliseconds(200);

    private readonly FakeMonitor _monitor = new();

    private MonitorViewModel Create(int brightness = 50, HdrState hdr = default) => new(_monitor, brightness, hdr);

    [Fact]
    public void Slider_keeps_working_after_a_write_throws()
    {
        var vm = Create();
        _monitor.OnWrite = _ => throw new COMException("Monitor went away");
        vm.Brightness = 60;
        Assert.Equal(60, _monitor.NextWrite());

        // Give the failed write time to finish, so the next one has to start a new writer.
        Thread.Sleep(QuietPeriod);
        _monitor.OnWrite = null;
        vm.Brightness = 70;

        Assert.Equal(70, _monitor.NextWrite());
    }

    [Fact]
    public void Value_queued_during_a_throwing_write_is_still_sent()
    {
        using var release = new ManualResetEventSlim();
        var vm = Create();
        _monitor.OnWrite = value =>
        {
            if (value != 60)
                return;
            release.Wait(Timeout);
            throw new COMException("Monitor went away");
        };

        vm.Brightness = 60;
        Assert.Equal(60, _monitor.NextWrite());
        vm.Brightness = 70;
        release.Set();

        Assert.Equal(70, _monitor.NextWrite());
    }

    [Fact]
    public void Only_the_latest_value_is_sent_while_a_write_is_running()
    {
        using var release = new ManualResetEventSlim();
        var vm = Create();
        _monitor.OnWrite = _ => release.Wait(Timeout);

        vm.Brightness = 60;
        Assert.Equal(60, _monitor.NextWrite());
        vm.Brightness = 61;
        vm.Brightness = 62;
        vm.Brightness = 63;
        release.Set();

        Assert.Equal(63, _monitor.NextWrite());
        Assert.False(_monitor.HasWriteWithin(QuietPeriod));
    }

    [Theory]
    [InlineData(-10, 0)]
    [InlineData(150, 100)]
    [InlineData(42.4, 42)]
    public void Brightness_is_rounded_and_clamped(double input, int expected)
    {
        var vm = Create();

        vm.Brightness = input;

        Assert.Equal(expected, vm.Brightness);
        Assert.Equal(expected, _monitor.NextWrite());
    }

    [Fact]
    public void Setting_the_same_value_does_nothing()
    {
        var vm = Create();
        var raised = false;
        vm.UserChanged += (_, _) => raised = true;

        vm.Brightness = 50;

        Assert.False(raised);
        Assert.False(_monitor.HasWriteWithin(QuietPeriod));
    }

    [Fact]
    public void Slider_is_locked_while_hdr_is_on()
    {
        var vm = Create(hdr: new HdrState(IsSupported: true, IsEnabled: true));

        vm.Brightness = 80;
        vm.ApplyLinkedDelta(10);

        Assert.False(vm.CanAdjustBrightness);
        Assert.Equal(50, vm.Brightness);
        Assert.False(_monitor.HasWriteWithin(QuietPeriod));
    }

    [Fact]
    public void User_change_reports_the_delta()
    {
        var vm = Create();
        var deltas = new List<double>();
        vm.UserChanged += (_, delta) => deltas.Add(delta);

        vm.Brightness = 65;

        Assert.Equal([15.0], deltas);
    }

    [Fact]
    public void Linked_change_writes_without_raising_user_changed()
    {
        var vm = Create();
        var raised = false;
        vm.UserChanged += (_, _) => raised = true;

        vm.ApplyLinkedDelta(-20);

        Assert.Equal(30, _monitor.NextWrite());
        Assert.False(raised);
    }

    [Fact]
    public async Task Refresh_reads_the_hardware_value()
    {
        var vm = Create();
        _monitor.Brightness = 35;

        await vm.RefreshAsync();

        Assert.Equal(35, vm.Brightness);
        Assert.False(_monitor.HasWriteWithin(QuietPeriod));
    }

    [Fact]
    public async Task Refresh_keeps_the_value_when_the_read_fails()
    {
        var vm = Create();
        _monitor.Brightness = null;

        await vm.RefreshAsync();

        Assert.Equal(50, vm.Brightness);
    }

    [Fact]
    public async Task Refresh_does_not_overwrite_a_change_in_progress()
    {
        using var release = new ManualResetEventSlim();
        var vm = Create();
        _monitor.OnWrite = _ => release.Wait(Timeout);
        vm.Brightness = 80;
        _monitor.NextWrite();

        await vm.RefreshAsync();
        release.Set();

        Assert.Equal(80, vm.Brightness);
    }
}
