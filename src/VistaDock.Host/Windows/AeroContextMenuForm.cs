using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using VistaDock.Host.Monitors;

namespace VistaDock.Host.Windows;

public sealed record AeroMenuEntry(
    string Label,
    Action? OnClick,
    bool IsSeparator = false,
    bool Enabled = true,
    string? Glyph = null);

/// <summary>
/// Custom-painted Windows Vista Aero glass context menu popup.
/// Renders independently of dock window bounds so it is never clipped on any screen edge.
/// </summary>
public sealed class AeroContextMenuForm : Form
{
    private const int ItemHeight = 26;
    private const int SeparatorHeight = 9;
    private const int GutterWidth = 28;
    private const int HorizontalPad = 14;
    private const int VerticalPad = 6;

    private readonly List<AeroMenuEntry> _entries;
    private readonly List<Rectangle> _itemBounds = [];
    private int _hoveredIndex = -1;

    private AeroContextMenuForm(List<AeroMenuEntry> entries)
    {
        _entries = entries;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        DoubleBuffered = true;
        BackColor = Color.FromArgb(242, 247, 253);
        Font = new Font("Segoe UI", 9.25f, FontStyle.Regular);

        int maxWidth = 188;
        using (var g = CreateGraphics())
        {
            foreach (var entry in _entries)
            {
                if (entry.IsSeparator) continue;
                var size = g.MeasureString(entry.Label, Font);
                maxWidth = Math.Max(maxWidth, (int)Math.Ceiling(size.Width) + GutterWidth + HorizontalPad * 2 + 12);
            }
        }

        int y = VerticalPad;
        foreach (var entry in _entries)
        {
            int h = entry.IsSeparator ? SeparatorHeight : ItemHeight;
            _itemBounds.Add(new Rectangle(4, y, maxWidth - 8, h));
            y += h;
        }

        Size = new Size(maxWidth, y + VerticalPad);
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ClassStyle |= 0x00020000; // CS_DROPSHADOW
            cp.ExStyle |= 0x00000080;   // WS_EX_TOOLWINDOW
            return cp;
        }
    }

    public static void ShowAt(Point screenPoint, MonitorManager monitorManager, IEnumerable<AeroMenuEntry> entries)
    {
        var list = entries.ToList();
        if (list.Count == 0) return;

        var menu = new AeroContextMenuForm(list);
        var display = monitorManager.GetDisplayContainingPoint(screenPoint);
        var work = display.WorkingArea;

        int x = Math.Clamp(screenPoint.X, work.Left + 4, Math.Max(work.Left + 4, work.Right - menu.Width - 4));
        int y = Math.Clamp(screenPoint.Y, work.Top + 4, Math.Max(work.Top + 4, work.Bottom - menu.Height - 4));
        menu.Location = new Point(x, y);
        menu.Show();
        menu.Activate();
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        if (!IsDisposed)
        {
            Close();
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int next = -1;
        for (int i = 0; i < _itemBounds.Count; i++)
        {
            if (!_entries[i].IsSeparator && _entries[i].Enabled && _itemBounds[i].Contains(e.Location))
            {
                next = i;
                break;
            }
        }
        if (next != _hoveredIndex)
        {
            _hoveredIndex = next;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hoveredIndex != -1)
        {
            _hoveredIndex = -1;
            Invalidate();
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left) return;
        for (int i = 0; i < _itemBounds.Count; i++)
        {
            var entry = _entries[i];
            if (!entry.IsSeparator && entry.Enabled && _itemBounds[i].Contains(e.Location))
            {
                Close();
                entry.OnClick?.Invoke();
                return;
            }
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Escape)
        {
            Close();
            return;
        }

        if (e.KeyCode is Keys.Down or Keys.Up)
        {
            int dir = e.KeyCode == Keys.Down ? 1 : -1;
            int count = _entries.Count;
            int idx = _hoveredIndex;
            for (int step = 0; step < count; step++)
            {
                idx = (idx + dir + count) % count;
                if (!_entries[idx].IsSeparator && _entries[idx].Enabled)
                {
                    _hoveredIndex = idx;
                    Invalidate();
                    break;
                }
            }
        }
        else if (e.KeyCode == Keys.Enter && _hoveredIndex >= 0 && _hoveredIndex < _entries.Count)
        {
            var entry = _entries[_hoveredIndex];
            if (!entry.IsSeparator && entry.Enabled)
            {
                Close();
                entry.OnClick?.Invoke();
            }
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

        var full = new Rectangle(0, 0, Width, Height);
        using (var bgBrush = new LinearGradientBrush(
            full,
            Color.FromArgb(245, 250, 255),
            Color.FromArgb(228, 239, 250),
            LinearGradientMode.Vertical))
        {
            g.FillRectangle(bgBrush, full);
        }

        // Vista Aero gutter
        using (var gutterBrush = new SolidBrush(Color.FromArgb(216, 231, 247)))
        {
            g.FillRectangle(gutterBrush, 1, 1, GutterWidth, Height - 2);
        }
        using (var gutterLine = new Pen(Color.FromArgb(182, 205, 229)))
        {
            g.DrawLine(gutterLine, GutterWidth + 1, 3, GutterWidth + 1, Height - 4);
        }
        using (var gutterHighlight = new Pen(Color.FromArgb(245, 251, 255)))
        {
            g.DrawLine(gutterHighlight, GutterWidth + 2, 3, GutterWidth + 2, Height - 4);
        }

        // Outer border + inner glow
        using (var outerPen = new Pen(Color.FromArgb(118, 146, 178)))
        {
            g.DrawRectangle(outerPen, 0, 0, Width - 1, Height - 1);
        }
        using (var innerPen = new Pen(Color.FromArgb(215, 255, 255, 255)))
        {
            g.DrawRectangle(innerPen, 1, 1, Width - 3, Height - 3);
        }

        for (int i = 0; i < _entries.Count; i++)
        {
            var entry = _entries[i];
            var rect = _itemBounds[i];

            if (entry.IsSeparator)
            {
                int midY = rect.Top + rect.Height / 2;
                using var darkSep = new Pen(Color.FromArgb(188, 208, 228));
                using var lightSep = new Pen(Color.FromArgb(246, 251, 255));
                g.DrawLine(darkSep, GutterWidth + 8, midY, Width - 8, midY);
                g.DrawLine(lightSep, GutterWidth + 8, midY + 1, Width - 8, midY + 1);
                continue;
            }

            if (i == _hoveredIndex && entry.Enabled)
            {
                DrawAeroSelectionPill(g, rect);
            }

            if (!string.IsNullOrEmpty(entry.Glyph))
            {
                using var glyphBrush = new SolidBrush(entry.Enabled ? Color.FromArgb(42, 86, 138) : Color.FromArgb(148, 162, 178));
                var glyphRect = new Rectangle(4, rect.Top, GutterWidth - 4, rect.Height);
                using var gf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                g.DrawString(entry.Glyph, Font, glyphBrush, glyphRect, gf);
            }

            using var textBrush = new SolidBrush(entry.Enabled ? Color.FromArgb(20, 32, 48) : Color.FromArgb(132, 145, 160));
            var textRect = new Rectangle(GutterWidth + 10, rect.Top, rect.Width - GutterWidth - 10, rect.Height);
            using var sf = new StringFormat { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter };
            g.DrawString(entry.Label, Font, textBrush, textRect, sf);
        }
    }

    private static void DrawAeroSelectionPill(Graphics g, Rectangle rect)
    {
        var topHalf = new Rectangle(rect.Left, rect.Top, rect.Width, rect.Height / 2);
        var botHalf = new Rectangle(rect.Left, rect.Top + rect.Height / 2, rect.Width, rect.Height - rect.Height / 2);

        using var topBrush = new LinearGradientBrush(topHalf, Color.FromArgb(240, 249, 255), Color.FromArgb(212, 236, 253), LinearGradientMode.Vertical);
        using var botBrush = new LinearGradientBrush(botHalf, Color.FromArgb(190, 224, 250), Color.FromArgb(217, 239, 255), LinearGradientMode.Vertical);
        g.FillRectangle(topBrush, topHalf);
        g.FillRectangle(botBrush, botHalf);

        using var borderPen = new Pen(Color.FromArgb(130, 178, 224));
        g.DrawRectangle(borderPen, rect.Left, rect.Top, rect.Width - 1, rect.Height - 1);
    }
}
