using System.Drawing;
using System.Drawing.Drawing2D;
using Forms = System.Windows.Forms;

namespace ControlDeck.App;

/// <summary>Draws the tray menu in the window's colours, dark or light, or in those of a Windows contrast theme.</summary>
internal sealed class MenuLook(bool dark) : Forms.ToolStripRenderer
{
    private readonly bool _contrast = Forms.SystemInformation.HighContrast;
    private readonly Color _back = Forms.SystemInformation.HighContrast ? SystemColors.Window : dark ? Color.FromArgb(0x1C, 0x1C, 0x1F) : Color.White;
    private readonly Color _text = Forms.SystemInformation.HighContrast ? SystemColors.WindowText : dark ? Color.FromArgb(0xFA, 0xFA, 0xFA) : Color.FromArgb(0x18, 0x18, 0x1B);
    private readonly Color _faint = Forms.SystemInformation.HighContrast ? SystemColors.WindowText : dark ? Color.FromArgb(0x9F, 0x9F, 0xA9) : Color.FromArgb(0x71, 0x71, 0x7B);
    private readonly Color _over = Forms.SystemInformation.HighContrast ? SystemColors.Highlight : dark ? Color.FromArgb(0x32, 0x32, 0x37) : Color.FromArgb(0xEE, 0xEE, 0xF0);
    private readonly Color _line = Forms.SystemInformation.HighContrast ? SystemColors.WindowText : dark ? Color.FromArgb(0x3A, 0x3A, 0x40) : Color.FromArgb(0xDD, 0xDD, 0xE0);

    protected override void OnRenderToolStripBackground(Forms.ToolStripRenderEventArgs e) => e.Graphics.Clear(_back);

    protected override void OnRenderToolStripBorder(Forms.ToolStripRenderEventArgs e)
    {
        using var pen = new Pen(_line);
        e.Graphics.DrawRectangle(pen, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
    }

    protected override void OnRenderMenuItemBackground(Forms.ToolStripItemRenderEventArgs e)
    {
        if (e.Item is not { Enabled: true } || !(e.Item.Selected || e.Item.Pressed))
        {
            return;
        }

        using var brush = new SolidBrush(_over);
        e.Graphics.FillRectangle(brush, 3, 1, e.Item.Width - 6, e.Item.Height - 2);
    }

    protected override void OnRenderItemText(Forms.ToolStripItemTextRenderEventArgs e)
    {
        // The menu draws a shortcut's keys as a second text of the same item.
        e.TextColor = e.Item.Enabled && (e.Text == e.Item.Text || e.Item is not Forms.ToolStripMenuItem) ? TextOn(e.Item) : _contrast ? TextOn(e.Item) : _faint;
        base.OnRenderItemText(e);
    }

    protected override void OnRenderArrow(Forms.ToolStripArrowRenderEventArgs e)
    {
        e.ArrowColor = e.Item?.Enabled == true ? TextOn(e.Item) : _faint;
        base.OnRenderArrow(e);
    }

    /// <summary>A contrast theme's highlight has a text colour of its own.</summary>
    private Color TextOn(Forms.ToolStripItem item) =>
        !_contrast ? _text
        : !item.Enabled ? SystemColors.GrayText
        : item.Selected || item.Pressed ? SystemColors.HighlightText : _text;

    protected override void OnRenderSeparator(Forms.ToolStripSeparatorRenderEventArgs e)
    {
        using var pen = new Pen(_line);
        e.Graphics.DrawLine(pen, 8, e.Item.Height / 2, e.Item.Width - 8, e.Item.Height / 2);
    }

    protected override void OnRenderItemCheck(Forms.ToolStripItemImageRenderEventArgs e)
    {
        var box = e.ImageRectangle;
        using var pen = new Pen(TextOn(e.Item), Math.Max(1.5f, box.Width / 10f));
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        e.Graphics.DrawLines(pen,
        [
            new PointF(box.Left + (box.Width * 0.2f), box.Top + (box.Height * 0.52f)),
            new PointF(box.Left + (box.Width * 0.42f), box.Top + (box.Height * 0.74f)),
            new PointF(box.Left + (box.Width * 0.82f), box.Top + (box.Height * 0.28f)),
        ]);
    }
}
