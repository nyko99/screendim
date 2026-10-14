using System.Runtime.InteropServices;
using ScreenDim.Native;

namespace ScreenDim.Monitors;

public static class MonitorManager
{
    private sealed record DisplayHandle(IntPtr Handle, string DeviceName, bool IsPrimary, int Left, int Top);

    /// <summary>
    /// Finds every connected display whose brightness can be controlled, ordered left to right.
    /// Blocking: DDC/CI probing can take a few hundred milliseconds per monitor.
    /// </summary>
    public static List<IMonitor> Enumerate()
    {
        var targets = DisplayConfig.GetActiveTargets();
        var wmiInstances = WmiMonitor.GetActiveInstanceNames();
        var result = new List<IMonitor>();

        foreach (var display in GetDisplayHandles().OrderBy(d => d.Left).ThenBy(d => d.Top))
        {
            var displayTargets = targets
                .Where(t => string.Equals(t.GdiDeviceName, display.DeviceName, StringComparison.OrdinalIgnoreCase))
                .ToList();

            // Built-in panels: WMI.
            var handledInternally = false;
            foreach (var target in displayTargets.Where(t => t.IsInternal))
            {
                var instance = wmiInstances.FirstOrDefault(w => WmiMonitor.Matches(w, target.DevicePath))
                    ?? (wmiInstances.Count == 1 ? wmiInstances[0] : null);
                if (instance is null)
                    continue;

                wmiInstances.Remove(instance);
                result.Add(new WmiMonitor(instance, NameOr(target.FriendlyName, "Built-in display"),
                    display.DeviceName, display.IsPrimary, new HdrControl(target)));
                handledInternally = true;
            }

            // External monitors: DDC/CI. One HMONITOR can map to several physical monitors when mirroring.
            var physicals = Dxva2.GetPhysicalMonitors(display.Handle);
            if (handledInternally && displayTargets.Count == 1)
            {
                foreach (var p in physicals)
                    Dxva2.DestroyPhysicalMonitor(p.hPhysicalMonitor);
                continue;
            }

            var externalTargets = displayTargets.Where(t => !t.IsInternal).ToList();
            for (var i = 0; i < physicals.Length; i++)
            {
                var physical = physicals[i];
                var target = i < externalTargets.Count ? externalTargets[i] : null;
                var name = NameOr(target?.FriendlyName, physical.szPhysicalMonitorDescription);

                var monitor = DdcMonitor.TryCreate(physical.hPhysicalMonitor, NameOr(name, "Display"),
                    display.DeviceName, display.IsPrimary, target is null ? null : new HdrControl(target));
                if (monitor is null)
                    Dxva2.DestroyPhysicalMonitor(physical.hPhysicalMonitor);
                else
                    result.Add(monitor);
            }
        }

        return result;
    }

    private static List<DisplayHandle> GetDisplayHandles()
    {
        var handles = new List<DisplayHandle>();
        User32.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMonitor, IntPtr _, ref User32.RECT _, IntPtr _) =>
        {
            var info = new User32.MONITORINFOEX { cbSize = Marshal.SizeOf<User32.MONITORINFOEX>() };
            if (User32.GetMonitorInfo(hMonitor, ref info))
            {
                handles.Add(new DisplayHandle(hMonitor, info.szDevice,
                    (info.dwFlags & User32.MONITORINFOF_PRIMARY) != 0,
                    info.rcMonitor.Left, info.rcMonitor.Top));
            }
            return true;
        }, IntPtr.Zero);
        return handles;
    }

    private static string NameOr(string? name, string fallback) =>
        string.IsNullOrWhiteSpace(name) ? fallback : name.Trim();
}
