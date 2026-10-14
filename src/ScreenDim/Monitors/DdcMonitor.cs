using ScreenDim.Native;

namespace ScreenDim.Monitors;

/// <summary>
/// External monitor controlled over DDC/CI (VCP code 0x10, luminance).
/// </summary>
internal sealed class DdcMonitor : IMonitor
{
    private const byte VcpBrightness = 0x10;
    private const int ReadAttempts = 3;
    private const int WriteAttempts = 2;

    private readonly object _lock = new();
    private IntPtr _handle;
    private uint _maximum;

    private DdcMonitor(IntPtr handle, uint maximum, string name, string deviceName, bool isPrimary, HdrControl? hdr)
    {
        _handle = handle;
        _maximum = maximum;
        Name = name;
        DeviceName = deviceName;
        IsPrimary = isPrimary;
        Hdr = hdr;
    }

    public string Name { get; }
    public string DeviceName { get; }
    public bool IsPrimary { get; }
    public HdrControl? Hdr { get; }

    /// <summary>
    /// Takes ownership of <paramref name="handle"/> if the monitor answers DDC/CI brightness queries.
    /// Returns null (and leaves the handle to the caller) otherwise.
    /// </summary>
    public static DdcMonitor? TryCreate(IntPtr handle, string name, string deviceName, bool isPrimary, HdrControl? hdr)
    {
        if (TryRead(handle, out _, out var maximum) && maximum > 0)
            return new DdcMonitor(handle, maximum, name, deviceName, isPrimary, hdr);
        return null;
    }

    public int? GetBrightness()
    {
        lock (_lock)
        {
            if (_handle == IntPtr.Zero || !TryRead(_handle, out var current, out var maximum) || maximum == 0)
                return null;

            _maximum = maximum;
            return (int)Math.Round(current * 100.0 / maximum);
        }
    }

    public bool SetBrightness(int percent)
    {
        percent = Math.Clamp(percent, 0, 100);
        lock (_lock)
        {
            if (_handle == IntPtr.Zero)
                return false;

            var value = (uint)Math.Round(percent * _maximum / 100.0);
            for (var i = 0; i < WriteAttempts; i++)
            {
                if (Dxva2.SetVCPFeature(_handle, VcpBrightness, value))
                    return true;
                Thread.Sleep(30);
            }
            return false;
        }
    }

    // DDC/CI over I2C is flaky; monitors regularly drop a request, so retry a few times.
    private static bool TryRead(IntPtr handle, out uint current, out uint maximum)
    {
        for (var i = 0; i < ReadAttempts; i++)
        {
            if (Dxva2.GetVCPFeatureAndVCPFeatureReply(handle, VcpBrightness, IntPtr.Zero, out current, out maximum))
                return true;
            Thread.Sleep(40);
        }
        current = maximum = 0;
        return false;
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_handle == IntPtr.Zero)
                return;
            Dxva2.DestroyPhysicalMonitor(_handle);
            _handle = IntPtr.Zero;
        }
    }
}
