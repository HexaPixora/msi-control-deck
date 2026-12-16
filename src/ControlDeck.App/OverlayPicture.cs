using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using ControlDeck.Core.Panel;

namespace ControlDeck.App;

/// <summary>
/// The figures on top of a game: one small see-through picture, drawn here and
/// handed to Windows only when a figure changed. A WPF window did the same for
/// about ten times the CPU time, and this must not cost the game anything.
/// Clicks and keys pass through it, it never takes focus, and the game's own
/// window, files and memory are not touched.
/// </summary>
internal sealed class OverlayPicture : IDisposable
{
    private const int PadX = 10, PadY = 5, LabelGap = 5, FigureGap = 14, Margin = 12;

    private static readonly Color Back = Color.FromArgb(0xB0, 0x09, 0x09, 0x0B);
    private static readonly Brush LabelBrush = new SolidBrush(Color.FromArgb(0xFF, 0xB8, 0xB8, 0xC0));

    // Not a WPF window: that takes WsExLayered away, and then nothing is drawn.
    private readonly NativeWindow _window = new();
    private IReadOnlyList<OverlayFigure> _shown = [];
    private (int X, int Y) _at;
    private float _scale;
    private Font? _label;
    private Font? _value;
    private Canvas? _canvas;

    public OverlayPicture()
    {
        _window.CreateHandle(new CreateParams
        {
            Caption = $"{Updater.AppName}: game figures",
            Style = unchecked((int)0x80000000), // WS_POPUP, not visible yet
            ExStyle = WsExNoActivate | WsExLayered | WsExToolWindow | WsExTransparent | WsExTopmost,
            Width = 1,
            Height = 1,
        });
    }

    public bool IsVisible { get; private set; }

    /// <summary>Shows the figures in a corner of <paramref name="game"/>, in screen pixels. Does nothing when nothing changed.</summary>
    public void Show(IReadOnlyList<OverlayFigure> figures, string corner, (int X, int Y, int Width, int Height) game)
    {
        var resized = Prepare(figures);
        var canvas = _canvas!;
        var at = OverlayText.Place(corner, game, (canvas.Width, canvas.Height), (int)(Margin * _scale));
        var changed = resized || !_shown.SequenceEqual(figures);
        if (changed)
        {
            Draw(canvas.Graphics, figures);
            _shown = figures;
        }

        if (changed || at != _at)
        {
            _at = at;
            canvas.Hand(_window.Handle, at);
        }

        if (!IsVisible)
        {
            IsVisible = true;

            // Above the game, which may have put itself on top since.
            SetWindowPos(_window.Handle, new IntPtr(-1), 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate | SwpShowWindow);
        }
    }

    public void Hide()
    {
        if (IsVisible)
        {
            IsVisible = false;
            ShowWindow(_window.Handle, 0);
        }
    }

    public void Dispose()
    {
        Hide();
        _canvas?.Dispose();
        _label?.Dispose();
        _value?.Dispose();
        _window.DestroyHandle();
    }

    /// <summary>Draws the figures into a picture file's bitmap, to check how they look.</summary>
    internal Bitmap Picture(IReadOnlyList<OverlayFigure> figures)
    {
        Prepare(figures);
        Draw(_canvas!.Graphics, figures);
        _shown = [];
        return new Bitmap(_canvas.Bitmap);
    }

    /// <summary>Makes the fonts and the canvas fit. True when the canvas is a new one.</summary>
    private bool Prepare(IReadOnlyList<OverlayFigure> figures)
    {
        var scale = GetDpiForWindow(_window.Handle) / 96f;
        if (scale != _scale || _label is null || _value is null)
        {
            _scale = scale;
            _label?.Dispose();
            _value?.Dispose();
            _label = new Font("Segoe UI", 12 * scale, GraphicsUnit.Pixel);
            _value = new Font("Segoe UI Semibold", 15 * scale, GraphicsUnit.Pixel);
            _canvas?.Dispose();
            _canvas = null;
        }

        // The widths come from the widest values, so they change only with the choice of figures.
        if (_canvas is not null && _shown.Count == figures.Count && _shown.Zip(figures).All(p => p.First.Label == p.Second.Label && p.First.Widest == p.Second.Widest))
        {
            return false;
        }

        using var screen = Graphics.FromHwnd(IntPtr.Zero);
        var width = (2 * PadX * scale) + figures.Sum(f => Width(screen, f.Label, _label) + (LabelGap * scale) + Width(screen, f.Widest, _value)) + ((figures.Count - 1) * FigureGap * scale);
        var height = (2 * PadY * scale) + _value.GetHeight(screen);
        _canvas?.Dispose();
        _canvas = new Canvas(Math.Max(1, (int)Math.Ceiling(width)), (int)Math.Ceiling(height));
        return true;
    }

    private void Draw(Graphics g, IReadOnlyList<OverlayFigure> figures)
    {
        var (label, value) = (_label!, _value!);
        g.Clear(Color.Transparent);
        using (var back = new SolidBrush(Back))
        using (var shape = Rounded(_canvas!.Width, _canvas.Height, 7 * _scale))
        {
            g.FillPath(back, shape);
        }

        var x = PadX * _scale;
        var top = PadY * _scale;
        var labelTop = top + Ascent(value, g) - Ascent(label, g); // Both on one base line.
        foreach (var figure in figures)
        {
            g.DrawString(figure.Label, label, LabelBrush, x, labelTop, StringFormat.GenericTypographic);
            x += Width(g, figure.Label, label) + (LabelGap * _scale);
            using var brush = new SolidBrush(ColourOf(figure.Tone));
            g.DrawString(figure.Value, value, brush, x, top, StringFormat.GenericTypographic);
            x += Width(g, figure.Widest, value) + (FigureGap * _scale);
        }

        g.Flush(FlushIntention.Sync);
    }

    private static Color ColourOf(Tone tone) => tone switch
    {
        Tone.Warn => Color.FromArgb(0xF5, 0xAE, 0x39),
        Tone.Bad => Color.FromArgb(0xFF, 0x8A, 0x8C), // Lighter than in the window: it has to be read at a glance on any picture.
        _ => Color.White,
    };

    private static float Width(Graphics g, string text, Font font) => g.MeasureString(text, font, PointF.Empty, StringFormat.GenericTypographic).Width;

    private static float Ascent(Font font, Graphics g) =>
        font.GetHeight(g) * font.FontFamily.GetCellAscent(font.Style) / font.FontFamily.GetLineSpacing(font.Style);

    private static GraphicsPath Rounded(float width, float height, float radius)
    {
        var path = new GraphicsPath();
        var d = radius * 2;
        path.AddArc(0, 0, d, d, 180, 90);
        path.AddArc(width - d - 1, 0, d, d, 270, 90);
        path.AddArc(width - d - 1, height - d - 1, d, d, 0, 90);
        path.AddArc(0, height - d - 1, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    /// <summary>A bitmap that both GDI+ draws on and Windows can take as the window's picture.</summary>
    private sealed class Canvas : IDisposable
    {
        private readonly IntPtr _dc;
        private readonly IntPtr _handle;
        private readonly IntPtr _before;

        public Canvas(int width, int height)
        {
            (Width, Height) = (width, height);
            var info = new BitmapInfo { Size = 40, Width = width, Height = -height, Planes = 1, BitCount = 32 };
            _dc = CreateCompatibleDC(IntPtr.Zero);
            _handle = CreateDIBSection(IntPtr.Zero, ref info, 0, out var bits, IntPtr.Zero, 0);
            if (_handle == IntPtr.Zero)
            {
                DeleteDC(_dc);
                throw new InvalidOperationException("Windows gave no memory for the game figures.");
            }

            _before = SelectObject(_dc, _handle);
            Bitmap = new Bitmap(width, height, width * 4, PixelFormat.Format32bppPArgb, bits);
            Graphics = Graphics.FromImage(Bitmap);
            Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        }

        public int Width { get; }

        public int Height { get; }

        public Bitmap Bitmap { get; }

        public Graphics Graphics { get; }

        public void Hand(IntPtr window, (int X, int Y) at)
        {
            var to = new Point(at.X, at.Y);
            var size = new Size(Width, Height);
            var from = Point.Empty;
            var blend = 0x01FF0000; // The picture's own transparency, all of it.
            if (!UpdateLayeredWindow(window, IntPtr.Zero, ref to, ref size, _dc, ref from, 0, ref blend, 2))
            {
                throw new System.ComponentModel.Win32Exception();
            }
        }

        public void Dispose()
        {
            Graphics.Dispose();
            Bitmap.Dispose();
            SelectObject(_dc, _before);
            DeleteObject(_handle);
            DeleteDC(_dc);
        }
    }

    private const int WsExTopmost = 0x8, WsExTransparent = 0x20, WsExToolWindow = 0x80, WsExLayered = 0x80000, WsExNoActivate = 0x08000000;
    private const uint SwpNoSize = 1, SwpNoMove = 2, SwpNoActivate = 0x10, SwpShowWindow = 0x40;

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
    {
        public int Size, Width, Height;
        public short Planes, BitCount;
        public int Compression, SizeImage, XPelsPerMeter, YPelsPerMeter, ColoursUsed, ColoursImportant, Colour;
    }

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr dc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateDIBSection(IntPtr dc, ref BitmapInfo info, uint usage, out IntPtr bits, IntPtr section, uint offset);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr dc, IntPtr item);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr item);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(IntPtr dc);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UpdateLayeredWindow(IntPtr window, IntPtr screen, ref Point to, ref Size size, IntPtr source, ref Point from, uint key, ref int blend, uint flags);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr window, int how);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr window);
}
