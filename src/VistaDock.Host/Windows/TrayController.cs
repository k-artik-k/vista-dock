using System.Drawing;
using System.Drawing.Drawing2D;
using VistaDock.Host.Interop;

namespace VistaDock.Host.Windows;

/// <summary>
/// Windows notification area icon and menu for VistaDock.
/// </summary>
public sealed class TrayController : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly Icon _icon;
    private readonly ToolStripMenuItem _showDockItem;
    private readonly ToolStripMenuItem _hideDockItem;

    public TrayController(
        Action showDock,
        Action hideDock,
        Action openSettings,
        Action restartDock,
        Action exitApp)
    {
        _icon = CreateVistaAeroOrbIcon();

        var menu = new ContextMenuStrip();
        _showDockItem = new ToolStripMenuItem("Show Dock", null, (_, _) => showDock());
        _hideDockItem = new ToolStripMenuItem("Hide Dock", null, (_, _) => hideDock());
        menu.Items.Add(_showDockItem);
        menu.Items.Add(_hideDockItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Settings...", null, (_, _) => openSettings());
        menu.Items.Add("Restart Dock", null, (_, _) => restartDock());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit VistaDock", null, (_, _) => exitApp());

        _notifyIcon = new NotifyIcon
        {
            Icon = _icon,
            Text = "VistaDock — Windows Vista Aero Dock",
            ContextMenuStrip = menu,
            Visible = true
        };
        _notifyIcon.DoubleClick += (_, _) => openSettings();
    }

    public void SetVisible(bool visible)
    {
        _notifyIcon.Visible = visible;
    }

    public void UpdateDockVisibilityState(bool isDockVisible)
    {
        _showDockItem.Enabled = !isDockVisible;
        _hideDockItem.Enabled = isDockVisible;
    }

    public void ShowInfoBalloon(string title, string message)
    {
        if (_notifyIcon.Visible)
        {
            _notifyIcon.ShowBalloonTip(3500, title, message, ToolTipIcon.Info);
        }
    }

    private static Icon CreateVistaAeroOrbIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);

        using (var path = new GraphicsPath())
        {
            path.AddEllipse(2, 2, 28, 28);
            using var pgb = new PathGradientBrush(path)
            {
                CenterPoint = new PointF(12, 10),
                CenterColor = Color.FromArgb(255, 165, 224, 255),
                SurroundColors = [Color.FromArgb(255, 24, 92, 178)]
            };
            g.FillEllipse(pgb, 2, 2, 28, 28);
        }

        using (var sheen = new LinearGradientBrush(
            new Rectangle(5, 3, 22, 13),
            Color.FromArgb(215, 255, 255, 255),
            Color.FromArgb(20, 255, 255, 255),
            LinearGradientMode.Vertical))
        {
            g.FillEllipse(sheen, 5, 3, 22, 12);
        }

        using (var rim = new Pen(Color.FromArgb(220, 18, 56, 112), 1.6f))
        {
            g.DrawEllipse(rim, 2, 2, 28, 28);
        }

        // Dock bar motif inside orb
        using (var shelfBrush = new SolidBrush(Color.FromArgb(235, 240, 248, 255)))
        {
            g.FillRectangle(shelfBrush, 7, 19, 18, 5);
        }

        IntPtr hIcon = bmp.GetHicon();
        try
        {
            return (Icon)Icon.FromHandle(hIcon).Clone();
        }
        finally
        {
            NativeMethods.DestroyIcon(hIcon);
        }
    }

    public void Dispose()
    {
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _icon.Dispose();
    }
}
