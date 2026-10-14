namespace ScreenDim.Monitors;

/// <summary>
/// A display whose brightness can be controlled. Methods may block (DDC/CI is slow),
/// so call them off the UI thread.
/// </summary>
public interface IMonitor : IDisposable
{
    string Name { get; }

    /// <summary>GDI device name, e.g. \\.\DISPLAY1.</summary>
    string DeviceName { get; }

    bool IsPrimary { get; }

    /// <summary>HDR switch for this display, or null if the display could not be identified.</summary>
    HdrControl? Hdr { get; }

    /// <summary>Current brightness in percent (0-100), or null if it could not be read.</summary>
    int? GetBrightness();

    bool SetBrightness(int percent);
}
