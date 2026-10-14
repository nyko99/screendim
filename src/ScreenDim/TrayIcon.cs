using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using Microsoft.Win32;
using ScreenDim.Native;

namespace ScreenDim;

internal sealed class TrayIcon : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly Icon _icon;

    public TrayIcon(Action toggleFlyout, Action reload, Action exit)
    {
        _icon = CreateSunIcon(IsLightTaskbar() ? Color.Black : Color.White);

        var startWithWindows = new ToolStripMenuItem("Start with Windows")
        {
            Checked = StartupRegistration.IsEnabled,
            CheckOnClick = true,
        };
        startWithWindows.CheckedChanged += (_, _) => StartupRegistration.SetEnabled(startWithWindows.Checked);

        var menu = new ContextMenuStrip();
        menu.Items.Add("Refresh displays", null, (_, _) => reload());
        menu.Items.Add(startWithWindows);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => exit());

        _notifyIcon = new NotifyIcon
        {
            Icon = _icon,
            Text = "ScreenDim",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _notifyIcon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
                toggleFlyout();
        };
    }

    private static bool IsLightTaskbar()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("SystemUsesLightTheme") is int value && value == 1;
    }

    private static Icon CreateSunIcon(Color color)
    {
        const int size = 32;
        using var bitmap = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var brush = new SolidBrush(color);
            using var pen = new Pen(color, 2.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round };

            const float center = size / 2f;
            const float core = 6.5f;
            g.FillEllipse(brush, center - core, center - core, core * 2, core * 2);

            for (var i = 0; i < 8; i++)
            {
                var angle = i * Math.PI / 4;
                var (sin, cos) = ((float)Math.Sin(angle), (float)Math.Cos(angle));
                g.DrawLine(pen, center + cos * 10.5f, center + sin * 10.5f, center + cos * 14f, center + sin * 14f);
            }
        }

        var hIcon = bitmap.GetHicon();
        try
        {
            using var temp = Icon.FromHandle(hIcon);
            return (Icon)temp.Clone();
        }
        finally
        {
            User32.DestroyIcon(hIcon);
        }
    }

    public void Dispose()
    {
        _notifyIcon.Visible = false;
        _notifyIcon.ContextMenuStrip?.Dispose();
        _notifyIcon.Dispose();
        _icon.Dispose();
    }
}
