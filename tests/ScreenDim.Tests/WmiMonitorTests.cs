using ScreenDim.Monitors;

namespace ScreenDim.Tests;

public class WmiMonitorTests
{
    private const string DevicePath =
        @"\\?\DISPLAY#BOE0868#5&1a2b3c4d&0&UID4353#{e6f07b5f-ee97-4a90-b076-33f57bf4eaa7}";

    [Theory]
    [InlineData(@"DISPLAY\BOE0868\5&1a2b3c4d&0&UID4353_0", true)]
    [InlineData(@"display\boe0868\5&1A2B3C4D&0&uid4353_0", true)]
    [InlineData(@"DISPLAY\BOE0868\5&1a2b3c4d&0&UID9999_0", false)]
    [InlineData(@"DISPLAY\LGD0555\5&1a2b3c4d&0&UID4353_0", false)]
    public void Matches_compares_model_and_instance(string instanceName, bool expected) =>
        Assert.Equal(expected, WmiMonitor.Matches(instanceName, DevicePath));

    [Theory]
    [InlineData("")]
    [InlineData(@"\\?\DISPLAY#BOE0868")]
    public void Matches_rejects_malformed_device_paths(string devicePath) =>
        Assert.False(WmiMonitor.Matches(@"DISPLAY\BOE0868\5&1a2b3c4d&0&UID4353_0", devicePath));
}
