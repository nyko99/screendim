using System.Collections.Concurrent;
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Failed_write_returns_the_slider_to_the_hardware_value(bool throws)
    {
        var vm = CreateWithoutContext();
        var deltas = new List<double>();
        vm.UserChanged += (_, delta) => deltas.Add(delta);
        _monitor.Brightness = 40;
        _monitor.AcceptWrite = _ => throws ? throw new COMException("Monitor went away") : false;
        var reverted = WhenBrightnessIs(vm, 40);

        vm.Brightness = 60;

        Assert.Equal(60, _monitor.NextWrite());
        await reverted.WaitAsync(Timeout);
        Assert.Equal(40, vm.Brightness);
        Assert.Equal([10.0], deltas);
        Assert.False(_monitor.HasWriteWithin(QuietPeriod));

        // The rejected value can be tried again.
        vm.Brightness = 60;
        Assert.Equal(60, _monitor.NextWrite());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Failed_write_falls_back_to_the_initial_value_when_the_read_fails(bool throws)
    {
        var vm = CreateWithoutContext();
        _monitor.AcceptWrite = _ => false;
        _monitor.OnRead = () => throws ? throw new COMException("Monitor went away") : null;
        var reverted = WhenBrightnessIs(vm, 50);

        vm.Brightness = 60;

        await reverted.WaitAsync(Timeout);
    }

    [Fact]
    public async Task Failed_write_falls_back_to_the_last_successful_write()
    {
        var vm = CreateWithoutContext();
        _monitor.Brightness = null;
        _monitor.AcceptWrite = value => value == 60;
        vm.Brightness = 60;
        Assert.Equal(60, _monitor.NextWrite());
        var reverted = WhenBrightnessIs(vm, 60);

        vm.Brightness = 70;

        await reverted.WaitAsync(Timeout);
    }

    [Fact]
    public async Task Failed_write_falls_back_to_the_last_refresh()
    {
        var vm = CreateWithoutContext();
        _monitor.Brightness = 35;
        await vm.RefreshAsync();
        _monitor.Brightness = null;
        _monitor.AcceptWrite = _ => false;
        var reverted = WhenBrightnessIs(vm, 35);

        vm.Brightness = 70;

        await reverted.WaitAsync(Timeout);
    }

    [Fact]
    public void Value_queued_during_a_rejected_write_wins()
    {
        using var release = new ManualResetEventSlim();
        var vm = CreateWithoutContext();
        var reads = 0;
        _monitor.OnRead = () =>
        {
            Interlocked.Increment(ref reads);
            return 40;
        };
        _monitor.AcceptWrite = value =>
        {
            release.Wait(Timeout);
            return value != 60;
        };

        vm.Brightness = 60;
        Assert.Equal(60, _monitor.NextWrite());
        vm.Brightness = 70;
        release.Set();

        // Without a context the revert would run before the next write, so it is safe to check now.
        Assert.Equal(70, _monitor.NextWrite());
        Assert.Equal(70, vm.Brightness);
        Assert.Equal(0, reads);
    }

    [Fact]
    public void Value_set_while_re_reading_after_a_failure_wins()
    {
        using var reading = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var vm = CreateWithoutContext();
        _monitor.AcceptWrite = value => value != 60;
        _monitor.OnRead = () =>
        {
            reading.Set();
            release.Wait(Timeout);
            return 40;
        };

        vm.Brightness = 60;
        Assert.Equal(60, _monitor.NextWrite());
        Assert.True(reading.Wait(Timeout));
        vm.Brightness = 70;
        release.Set();

        Assert.Equal(70, _monitor.NextWrite());
        Assert.Equal(70, vm.Brightness);
    }

    [Fact]
    public void Revert_runs_on_the_ui_context_and_yields_to_a_newer_value()
    {
        var ui = new ManualContext();
        var vm = Create(ui);
        _monitor.Brightness = 40;
        _monitor.AcceptWrite = value => value == 70;

        vm.Brightness = 60;
        var revert = ui.NextPost();
        Assert.Equal(60, vm.Brightness);
        revert();
        Assert.Equal(40, vm.Brightness);

        vm.Brightness = 60;
        revert = ui.NextPost();
        vm.Brightness = 70;
        revert();
        Assert.Equal(70, vm.Brightness);
    }

    [Fact]
    public async Task Slider_keeps_working_when_a_revert_handler_throws()
    {
        var vm = CreateWithoutContext();
        _monitor.Brightness = 40;
        _monitor.AcceptWrite = value => value != 60;
        var reverted = WhenBrightnessIs(vm, 40);
        vm.PropertyChanged += (_, _) =>
        {
            if (vm.Brightness == 40)
                throw new InvalidOperationException("Handler failed");
        };

        // The writer may revert before this setter has notified, in which case the handler throws here too.
        Record.Exception(() => vm.Brightness = 60);
        Assert.Equal(60, _monitor.NextWrite());
        await reverted.WaitAsync(Timeout);
        vm.Brightness = 70;

        Assert.Equal(70, _monitor.NextWrite());
    }

    [Fact]
    public async Task Refresh_started_before_a_change_does_not_overwrite_it()
    {
        using var reading = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var vm = Create();
        _monitor.OnRead = () =>
        {
            reading.Set();
            release.Wait(Timeout);
            return 50;
        };

        var refresh = vm.RefreshAsync();
        Assert.True(reading.Wait(Timeout));
        vm.Brightness = 80;
        Assert.Equal(80, _monitor.NextWrite());
        // Let the write finish, so only the change itself can tell that the reading is outdated.
        Thread.Sleep(QuietPeriod);
        release.Set();
        await refresh;

        Assert.Equal(80, vm.Brightness);
    }

    [Fact]
    public async Task Refresh_started_during_a_write_does_not_overwrite_it()
    {
        using var release = new ManualResetEventSlim();
        var vm = Create();
        _monitor.OnWrite = _ => release.Wait(Timeout);
        _monitor.OnRead = () =>
        {
            // The write finishes while the old value is on its way back.
            release.Set();
            Thread.Sleep(QuietPeriod);
            return 50;
        };
        vm.Brightness = 80;
        Assert.Equal(80, _monitor.NextWrite());

        await vm.RefreshAsync();
        release.Set();

        Assert.Equal(80, vm.Brightness);
    }

    // xUnit's own context may be busy with blocked tests, so tests that wait for a revert choose the context.
    private MonitorViewModel CreateWithoutContext() => Create(context: null);

    private MonitorViewModel Create(SynchronizationContext? context)
    {
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(context);
        try
        {
            return Create();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    /// <summary>Completes when the view model announces that the slider is at the given value.</summary>
    private static Task WhenBrightnessIs(MonitorViewModel vm, double value)
    {
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(vm.Brightness) && vm.Brightness == value)
                reached.TrySetResult();
        };
        return reached.Task;
    }

    /// <summary>Stands in for the UI thread: posted work runs when the test says so.</summary>
    private sealed class ManualContext : SynchronizationContext
    {
        private readonly BlockingCollection<Action> _posts = [];

        public override void Post(SendOrPostCallback d, object? state) => _posts.Add(() => d(state));

        public Action NextPost() =>
            _posts.TryTake(out var post, Timeout)
                ? post
                : throw new TimeoutException("Nothing was posted to the UI context.");
    }
}
