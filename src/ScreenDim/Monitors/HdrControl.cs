using ScreenDim.Native;

namespace ScreenDim.Monitors;

public readonly record struct HdrState(bool IsSupported, bool IsEnabled);

/// <summary>
/// Switches HDR for one display, like the "Use HDR" toggle in Windows Settings.
/// Blocking: switching makes the screen go dark briefly, and the call returns after the mode change.
/// </summary>
public sealed class HdrControl
{
    private readonly DisplayConfig.TargetInfo _target;

    internal HdrControl(DisplayConfig.TargetInfo target) => _target = target;

    public HdrState GetState()
    {
        var (supported, enabled) = DisplayConfig.GetHdrState(_target);
        return new HdrState(supported, enabled);
    }

    public bool SetEnabled(bool enabled) => DisplayConfig.SetHdrState(_target, enabled);
}
