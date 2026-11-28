using System.Drawing;
using VistaDock.Host.Interop;

namespace VistaDock.Host.Windows;

/// <summary>
/// Companion Win32 Windows 11 DWM Acrylic backdrop window positioned immediately below DockWindowForm.
/// Uses DWMWA_SYSTEMBACKDROP_TYPE (Acrylic) + DWMWA_WINDOW_CORNER_PREFERENCE (DWMWCP_ROUND) +
/// DWMWA_BORDER_COLOR (NONE) without SetWindowRgn, so corners are hardware anti-aliased and rounded.
/// </summary>
public sealed class GlassBackdropForm : Form
{
    private IntPtr _targetTopWindow;
    private bool _blurEnabled = true;
    private int _cornerRadiusPx = 9;
    private bool _isCurrentlyShown;

    public GlassBackdropForm()
    {
        SetStyle(ControlStyles.SupportsTransparentBackColor, true);
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        BackColor = Color.Black;
        Text = "VistaDock Glass Backdrop";
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= unchecked((int)(
                NativeMethods.WS_EX_TOOLWINDOW |
                NativeMethods.WS_EX_NOACTIVATE |
                NativeMethods.WS_EX_TRANSPARENT |
                NativeMethods.WS_EX_TOPMOST));
            return cp;
        }
    }

    protected override bool ShowWithoutActivation => true;

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        var margins = new NativeMethods.MARGINS(-1);
        _ = NativeMethods.DwmExtendFrameIntoClientArea(Handle, ref margins);

        int one = 1;
        _ = NativeMethods.DwmSetWindowAttribute(Handle, NativeMethods.DWMWA_EXCLUDED_FROM_PEEK, ref one, sizeof(int));

        int borderNone = NativeMethods.DWMWA_COLOR_NONE;
        _ = NativeMethods.DwmSetWindowAttribute(Handle, NativeMethods.DWMWA_BORDER_COLOR, ref borderNone, sizeof(int));

        ApplyBlurComposition();
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        e.Graphics.Clear(Color.Transparent);
    }

    public void ConfigureStyle(bool enabled, string theme, string hexTint, double dockTransparency, int blurAmount, int cornerRadiusPx)
    {
        _blurEnabled = enabled && blurAmount > 0;
        _cornerRadiusPx = Math.Max(0, cornerRadiusPx);

        if (IsHandleCreated)
        {
            ApplyBlurComposition();
        }
    }

    public void HideImmediate()
    {
        if (!IsHandleCreated) return;
        if (_isCurrentlyShown || Visible)
        {
            _isCurrentlyShown = false;
            NativeMethods.ShowWindow(Handle, NativeMethods.SW_HIDE);
        }
    }

    public void SyncToShelf(IntPtr dockHwnd, Rectangle screenShelfRect, int cornerRadiusPx, bool visible)
    {
        _targetTopWindow = dockHwnd;
        _cornerRadiusPx = Math.Max(0, cornerRadiusPx);
        if (!IsHandleCreated) return;

        if (!visible || !_blurEnabled || screenShelfRect.Width < 16 || screenShelfRect.Height < 16)
        {
            HideImmediate();
            return;
        }

        // Inset inside the CSS glass shelf so Windows 11's ~8px hardware rounded Acrylic corners
        // never poke outside custom CSS border-radius values.
        int inset = Math.Max(2, (int)Math.Ceiling(Math.Max(0, _cornerRadiusPx - 8) * 0.42) + 2);
        var insetRect = Rectangle.Inflate(screenShelfRect, -inset, -inset);
        int w = Math.Max(8, insetRect.Width);
        int h = Math.Max(8, insetRect.Height);

        ApplyCornerPreference();

        // Keep DockWindowForm strictly on top of backdrop in Z-order
        if (_targetTopWindow != IntPtr.Zero)
        {
            NativeMethods.SetWindowPos(
                _targetTopWindow,
                NativeMethods.HWND_TOPMOST,
                0, 0, 0, 0,
                NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
        }

        IntPtr insertAfter = _targetTopWindow != IntPtr.Zero ? _targetTopWindow : NativeMethods.HWND_TOPMOST;
        NativeMethods.SetWindowPos(
            Handle,
            insertAfter,
            insetRect.Left,
            insetRect.Top,
            w,
            h,
            NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
        _isCurrentlyShown = true;
    }

    private void ApplyCornerPreference()
    {
        int pref = _cornerRadiusPx > 0 ? NativeMethods.DWMWCP_ROUND : NativeMethods.DWMWCP_DONOTROUND;
        _ = NativeMethods.DwmSetWindowAttribute(Handle, NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, sizeof(int));
    }

    private void ApplyBlurComposition()
    {
        ApplyCornerPreference();
        if (NativeMethods.DwmIsCompositionEnabled(out bool dwmEnabled) == 0 && dwmEnabled && _blurEnabled)
        {
            int backdrop = NativeMethods.DWMSBT_TRANSIENTWINDOW;
            _ = NativeMethods.DwmSetWindowAttribute(Handle, NativeMethods.DWMWA_SYSTEMBACKDROP_TYPE, ref backdrop, sizeof(int));
        }
        else
        {
            int none = NativeMethods.DWMSBT_NONE;
            _ = NativeMethods.DwmSetWindowAttribute(Handle, NativeMethods.DWMWA_SYSTEMBACKDROP_TYPE, ref none, sizeof(int));
        }
    }
}
