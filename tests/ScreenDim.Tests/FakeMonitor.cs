using System.Collections.Concurrent;
using ScreenDim.Monitors;

namespace ScreenDim.Tests;

/// <summary>In-memory monitor, so the tests need no display hardware.</summary>
internal sealed class FakeMonitor : IMonitor
{
    private readonly BlockingCollection<int> _writes = [];

    public string Name => "Fake";
    public string DeviceName => @"\\.\DISPLAY1";
    public bool IsPrimary => true;
    public HdrControl? Hdr => null;

    public int? Brightness { get; set; } = 50;

    /// <summary>Runs inside every write, after it was recorded. May block or throw.</summary>
    public Action<int>? OnWrite { get; set; }

    public int? GetBrightness() => Brightness;

    public bool SetBrightness(int percent)
    {
        _writes.Add(percent);
        OnWrite?.Invoke(percent);
        return true;
    }

    /// <summary>Waits for the next write to arrive and returns its value.</summary>
    public int NextWrite() =>
        _writes.TryTake(out var value, TimeSpan.FromSeconds(5))
            ? value
            : throw new TimeoutException("No brightness write reached the monitor.");

    public bool HasWriteWithin(TimeSpan time) => _writes.TryTake(out _, time);

    public void Dispose()
    {
    }
}
