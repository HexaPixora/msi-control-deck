using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ControlDeck.Core.Panel;

namespace ControlDeck.App.Native;

/// <summary>
/// The colours drifting behind the window. Each step works out a tiny picture,
/// which is stretched over the window, twelve times a second: the shapes are
/// too slow and too soft for more to show. It stands still unless told to move.
/// </summary>
internal sealed class Liquid : FrameworkElement
{
    private const int Columns = 96;
    private const int Rows = 66;

    /// <summary>How long one colour takes to turn into the next.</summary>
    private static readonly TimeSpan Turn = TimeSpan.FromSeconds(1.1);

    private readonly WriteableBitmap _picture = new(Columns, Rows, 96, 96, PixelFormats.Bgr32, null);
    private readonly int[] _points = new int[Columns * Rows];
    private readonly Stopwatch _moving = new();
    private readonly Stopwatch _turning = new();
    private LiquidTint _from = LiquidTint.Of("blue");
    private LiquidTint _to = LiquidTint.Of("blue");
    private Rgb _background;
    private double _strength = 1;
    private double _limit = 1;
    private bool _plain;
    private bool _steps;

    public Liquid()
    {
        IsHitTestVisible = false;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.Linear);

        // Not at the start of their way, where the shapes sit in the corners.
        Started = TimeSpan.FromSeconds(9);
    }

    private TimeSpan Started { get; }

    /// <summary>Drifts from where it stood, or rests there.</summary>
    public void Run(bool moves)
    {
        if (moves == _moving.IsRunning)
        {
            return;
        }

        if (moves)
        {
            _moving.Start();
            Listen(true);
        }
        else
        {
            _moving.Stop();
            Listen(_turning.IsRunning);
        }
    }

    /// <param name="plain">Only the background, for a contrast theme.</param>
    public void Show(LiquidTint tint, IReadOnlyDictionary<string, Rgb> colours, double strength, bool plain)
    {
        _background = colours["Background"];
        _strength = strength;
        _limit = LiquidField.Limit(colours);
        _plain = plain;
        if (tint != _to)
        {
            _from = Now;
            _to = tint;
            _turning.Reset();
            if (Motion.On && IsVisible)
            {
                _turning.Start();
                Listen(true);
            }
        }

        Step();
    }

    protected override void OnRender(DrawingContext dc) => dc.DrawImage(_picture, new Rect(0, 0, ActualWidth, ActualHeight));

    private LiquidTint Now => _turning.IsRunning ? _from.Towards(_to, Math.Min(1, _turning.Elapsed / Turn)) : _to;

    private void Step()
    {
        LiquidField.Paint(_points, Columns, Rows, (Started + _moving.Elapsed).TotalSeconds, Now, _background, _plain ? 0 : _strength, _limit);
        _picture.WritePixels(new Int32Rect(0, 0, Columns, Rows), _points, Columns * 4, 0);
        if (_turning.IsRunning && _turning.Elapsed >= Turn)
        {
            _turning.Reset();
            Listen(_moving.IsRunning);
        }
    }

    private void Listen(bool steps)
    {
        if (steps == _steps)
        {
            return;
        }

        _steps = steps;
        if (steps)
        {
            Motion.Beat += Step;
        }
        else
        {
            Motion.Beat -= Step;
        }
    }
}
