using System.Drawing;
using System.Runtime.InteropServices;
using VistaDock.Core.Dock;
using VistaDock.Host.Interop;

namespace VistaDock.Host.Monitors;

public sealed record DisplayDescriptor(
    string DeviceName,
    string FriendlyName,
    Rectangle Bounds,
    Rectangle WorkingArea,
    bool IsPrimary,
    uint Dpi,
    double ScaleFactor)
{
    public MonitorGeometry ToGeometry() => new(
        DeviceName,
        new IntRect(Bounds.Left, Bounds.Top, Bounds.Width, Bounds.Height),
        new IntRect(WorkingArea.Left, WorkingArea.Top, WorkingArea.Width, WorkingArea.Height),
        IsPrimary,
        ScaleFactor);
}

/// <summary>
/// Enumerates monitors, computes per-monitor DPI scaling, and reads Windows taskbar bounds
/// without modifying or interfering with the Windows taskbar.
/// </summary>
public sealed class MonitorManager
{
    private const uint MONITOR_DEFAULTTONEAREST = 2;
    private const int MDT_EFFECTIVE_DPI = 0;

    public IReadOnlyList<DisplayDescriptor> GetAllDisplays()
    {
        var list = new List<DisplayDescriptor>();
        var screens = Screen.AllScreens;

        for (int i = 0; i < screens.Length; i++)
        {
            var screen = screens[i];
            uint dpi = GetDpiForScreen(screen);
            string friendly = screen.Primary
                ? $"Display {i + 1} (Primary)"
                : $"Display {i + 1} ({screen.Bounds.Width}x{screen.Bounds.Height})";

            list.Add(new DisplayDescriptor(
                screen.DeviceName,
                friendly,
                screen.Bounds,
                screen.WorkingArea,
                screen.Primary,
                dpi,
                dpi / 96.0));
        }

        if (list.Count == 0)
        {
            list.Add(new DisplayDescriptor(
                "PRIMARY",
                "Primary Display",
                new Rectangle(0, 0, 1920, 1080),
                new Rectangle(0, 0, 1920, 1040),
                true,
                96,
                1.0));
        }

        return list;
    }

    public DisplayDescriptor GetPrimaryDisplay()
    {
        var all = GetAllDisplays();
        return all.FirstOrDefault(d => d.IsPrimary) ?? all[0];
    }

    public DisplayDescriptor ResolveDisplay(string? deviceName)
    {
        var all = GetAllDisplays();
        if (!string.IsNullOrWhiteSpace(deviceName))
        {
            var match = all.FirstOrDefault(d =>
                string.Equals(d.DeviceName, deviceName, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                return match;
            }
        }
        return all.FirstOrDefault(d => d.IsPrimary) ?? all[0];
    }

    public DisplayDescriptor GetDisplayContainingPoint(Point screenPoint)
    {
        var all = GetAllDisplays();
        return all.FirstOrDefault(d => d.Bounds.Contains(screenPoint)) ?? GetPrimaryDisplay();
    }

    public static Rectangle? GetPrimaryTaskbarBounds()
    {
        var abd = new NativeMethods.APPBARDATA
        {
            cbSize = (uint)Marshal.SizeOf<NativeMethods.APPBARDATA>()
        };
        if (NativeMethods.SHAppBarMessage(NativeMethods.ABM_GETTASKBARPOS, ref abd) != 0)
        {
            return new Rectangle(abd.rc.Left, abd.rc.Top, abd.rc.Width, abd.rc.Height);
        }

        var hwnd = NativeMethods.FindWindow("Shell_TrayWnd", null);
        if (hwnd != IntPtr.Zero && NativeMethods.GetWindowRect(hwnd, out var rc))
        {
            return new Rectangle(rc.Left, rc.Top, rc.Width, rc.Height);
        }
        return null;
    }

    private static uint GetDpiForScreen(Screen screen)
    {
        try
        {
            var pt = new NativeMethods.POINT
            {
                X = screen.Bounds.Left + Math.Max(1, screen.Bounds.Width / 2),
                Y = screen.Bounds.Top + Math.Max(1, screen.Bounds.Height / 2)
            };
            IntPtr hMon = NativeMethods.MonitorFromPoint(pt, MONITOR_DEFAULTTONEAREST);
            if (hMon != IntPtr.Zero &&
                NativeMethods.GetDpiForMonitor(hMon, MDT_EFFECTIVE_DPI, out uint dpiX, out _) == 0 &&
                dpiX >= 96)
            {
                return dpiX;
            }
        }
        catch
        {
        }
        return 96;
    }
}
