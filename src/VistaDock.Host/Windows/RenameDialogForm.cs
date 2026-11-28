using System.Drawing;
using System.Drawing.Drawing2D;

namespace VistaDock.Host.Windows;

/// <summary>
/// Compact Windows Vista Aero input dialog for inline rename, section creation, or renaming sections.
/// </summary>
public sealed class RenameDialogForm : Form
{
    private readonly TextBox _input;
    public string EnteredText => _input.Text.Trim();

    private RenameDialogForm(string title, string promptLabel, string initialValue)
    {
        Text = title;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterScreen;
        TopMost = true;
        ClientSize = new Size(370, 138);
        BackColor = Color.FromArgb(236, 244, 252);
        Font = new Font("Segoe UI", 9.5f);

        var header = new Panel { Dock = DockStyle.Top, Height = 36 };
        header.Paint += (_, e) =>
        {
            using var brush = new LinearGradientBrush(
                header.ClientRectangle,
                Color.FromArgb(212, 232, 251),
                Color.FromArgb(164, 204, 242),
                LinearGradientMode.Vertical);
            e.Graphics.FillRectangle(brush, header.ClientRectangle);
            using var line = new Pen(Color.FromArgb(124, 166, 208));
            e.Graphics.DrawLine(line, 0, header.Height - 1, header.Width, header.Height - 1);
            using var tb = new SolidBrush(Color.FromArgb(22, 46, 78));
            e.Graphics.DrawString(promptLabel, new Font("Segoe UI", 9.5f, FontStyle.Bold), tb, 14, 9);
        };
        Controls.Add(header);

        _input = new TextBox
        {
            Location = new Point(16, 52),
            Width = 338,
            Text = initialValue,
            BorderStyle = BorderStyle.FixedSingle
        };
        Controls.Add(_input);

        var okBtn = new Button
        {
            Text = "OK",
            DialogResult = DialogResult.OK,
            Location = new Point(192, 94),
            Size = new Size(78, 28)
        };
        var cancelBtn = new Button
        {
            Text = "Cancel",
            DialogResult = DialogResult.Cancel,
            Location = new Point(276, 94),
            Size = new Size(78, 28)
        };
        Controls.Add(okBtn);
        Controls.Add(cancelBtn);

        AcceptButton = okBtn;
        CancelButton = cancelBtn;
    }

    public static string? Prompt(string title, string promptLabel, string initialValue)
    {
        using var dlg = new RenameDialogForm(title, promptLabel, initialValue);
        if (dlg.ShowDialog() == DialogResult.OK && !string.IsNullOrWhiteSpace(dlg.EnteredText))
        {
            return dlg.EnteredText;
        }
        return null;
    }
}
