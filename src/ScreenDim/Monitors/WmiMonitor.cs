using System.Management;

namespace ScreenDim.Monitors;

/// <summary>
/// Built-in laptop panel controlled through WMI (WmiMonitorBrightness).
/// </summary>
internal sealed class WmiMonitor : IMonitor
{
    private const string Scope = @"root\WMI";

    private readonly string _instanceName;

    public WmiMonitor(string instanceName, string name, string deviceName, bool isPrimary, HdrControl? hdr)
    {
        _instanceName = instanceName;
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
    /// Instance names of all active WMI-controllable panels (empty on most desktops).
    /// Throws if WMI itself fails, e.g. a COMException right after resume.
    /// </summary>
    public static List<string> GetActiveInstanceNames()
    {
        var names = new List<string>();
        try
        {
            using var searcher = new ManagementObjectSearcher(Scope,
                "SELECT InstanceName FROM WmiMonitorBrightness WHERE Active = TRUE");
            foreach (ManagementObject obj in searcher.Get())
            {
                using (obj)
                {
                    if (obj["InstanceName"] is string name)
                        names.Add(name);
                }
            }
        }
        catch (ManagementException ex) when (ex.ErrorCode is ManagementStatus.NotSupported or ManagementStatus.InvalidClass)
        {
            // "Not supported" on machines without a WMI brightness provider.
        }
        return names;
    }

    /// <summary>
    /// Matches a DisplayConfig device path (\\?\DISPLAY#BOE0868#5&amp;...&amp;UID4353#{guid})
    /// to a WMI instance name (DISPLAY\BOE0868\5&amp;...&amp;UID4353_0).
    /// </summary>
    public static bool Matches(string instanceName, string devicePath)
    {
        var parts = devicePath.Split('#');
        if (parts.Length < 3)
            return false;
        var prefix = $@"DISPLAY\{parts[1]}\{parts[2]}";
        return instanceName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    public int? GetBrightness()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(Scope,
                $"SELECT CurrentBrightness FROM WmiMonitorBrightness WHERE InstanceName = '{EscapeWql(_instanceName)}'");
            foreach (ManagementObject obj in searcher.Get())
            {
                using (obj)
                    return Convert.ToInt32(obj["CurrentBrightness"]);
            }
        }
        catch (ManagementException)
        {
        }
        return null;
    }

    public bool SetBrightness(int percent)
    {
        percent = Math.Clamp(percent, 0, 100);
        try
        {
            using var searcher = new ManagementObjectSearcher(Scope,
                $"SELECT * FROM WmiMonitorBrightnessMethods WHERE InstanceName = '{EscapeWql(_instanceName)}'");
            foreach (ManagementObject obj in searcher.Get())
            {
                using (obj)
                {
                    obj.InvokeMethod("WmiSetBrightness", [(uint)1, (byte)percent]);
                    return true;
                }
            }
        }
        catch (ManagementException)
        {
        }
        return false;
    }

    private static string EscapeWql(string value) => value.Replace(@"\", @"\\").Replace("'", @"\'");

    public void Dispose()
    {
    }
}
