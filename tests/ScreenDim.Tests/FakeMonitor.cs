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

    /// <summary>Decides whether a write is accepted; by default all are.</summary>
    public Func<int, bool>? AcceptWrite { get; set; }

    /// <summary>Replaces <see cref="Brightness"/> as the source of reads. May block or throw.</summary>
    public Func<int?>? OnRead { get; set; }

    public int? GetBrightness() => OnRead is { } read ? read() : Brightness;

    public bool SetBrightness(int percent)
    {
        _writes.Add(percent);
        OnWrite?.Invoke(percent);
        return AcceptWrite?.Invoke(percent) ?? true;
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
