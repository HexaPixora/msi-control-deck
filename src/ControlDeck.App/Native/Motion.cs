using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace ControlDeck.App.Native;

/// <summary>
/// The window's small movements. Each asks here first: with <see cref="On"/>
/// off, everything is at its place at once. Nothing moves longer than a second.
/// </summary>
internal static class Motion
{
    /// <summary>The soft end of a movement.</summary>
    private static readonly IEasingFunction Soft = Frozen(new QuinticEase { EasingMode = EasingMode.EaseOut });

    /// <summary>A little past the end and back.</summary>
    private static readonly IEasingFunction Spring = Frozen(new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.45 });

    private static readonly DispatcherTimer Clock = new(TimeSpan.FromSeconds(BeatSeconds), DispatcherPriority.Background, (_, _) => _beats?.Invoke(), Dispatcher.CurrentDispatcher) { IsEnabled = false };

    private static Action? _beats;
    private static bool _window;

    /// <summary>Buttons answer, choices slide, cards rise and numbers count.</summary>
    public static bool On
    {
        get => _window || Panel;
        set => _window = value;
    }

    /// <summary>The tray's panel is open, whether the window is or not.</summary>
    public static bool Panel { get; set; }

    /// <summary>What never ends: the fan and the battery's waves. Only while the liquid moves too.</summary>
    public static bool Flows { get; private set; }

    /// <summary><see cref="Flows"/> changed.</summary>
    public static event Action? FlowChanged;

    /// <summary>
    /// The one clock of everything that never ends, twelve times a second. Each step has the
    /// window put together anew, so a clock for each moving part would cost that many times as much.
    /// It runs only while somebody listens: listen only while in sight.
    /// </summary>
    public static event Action? Beat
    {
        add
        {
            _beats += value;
            Clock.Start();
        }

        remove
        {
            _beats -= value;
            Clock.IsEnabled = _beats is not null;
        }
    }

    /// <summary>The time from one beat to the next, in seconds.</summary>
    public const double BeatSeconds = 1 / 12d;

    public static void Flow(bool flows)
    {
        if (Flows != flows)
        {
            Flows = flows;
            FlowChanged?.Invoke();
        }
    }

    public static void To<T>(T target, DependencyProperty property, double value, int milliseconds, bool spring = false, int delay = 0)
        where T : DependencyObject, IAnimatable
    {
        if (!On)
        {
            target.BeginAnimation(property, null);
            target.SetValue(property, value);
            return;
        }

        var way = new DoubleAnimation(value, TimeSpan.FromMilliseconds(milliseconds))
        {
            EasingFunction = spring ? Spring : Soft,
            BeginTime = TimeSpan.FromMilliseconds(delay),
        };
        if (milliseconds >= 600)
        {
            // A long way looks as smooth with half the pictures.
            Timeline.SetDesiredFrameRate(way, 30);
        }

        target.BeginAnimation(property, way);
    }

    /// <summary>The cards of a page come up one after the other.</summary>
    public static void Rise(DependencyObject page)
    {
        if (!On)
        {
            return;
        }

        var order = 0;
        foreach (var card in Cards(page).Take(9))
        {
            var move = new TranslateTransform();
            card.RenderTransform = move;
            var wait = TimeSpan.FromMilliseconds(45 * order++);
            var time = TimeSpan.FromMilliseconds(550);
            move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(18, 0, time) { BeginTime = wait, EasingFunction = Soft, FillBehavior = FillBehavior.Stop });

            // Hidden until its turn, then left without an animation: the value under it is the usual 1.
            var show = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
            show.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            show.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(wait)));
            show.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(wait + time), Soft));
            card.BeginAnimation(UIElement.OpacityProperty, show);
        }
    }

    /// <summary>A window part comes in from a little above or below its place.</summary>
    public static void Enter(FrameworkElement part, double from)
    {
        part.ShowIf(true);
        if (!On)
        {
            part.Opacity = 1;
            part.RenderTransform = Transform.Identity;
            return;
        }

        var move = new TranslateTransform(0, from);
        part.RenderTransform = move;
        part.Opacity = 0;
        To(move, TranslateTransform.YProperty, 0, 420, spring: true);
        To(part, UIElement.OpacityProperty, 1, 220);
    }

    /// <summary>The topmost cards inside an element, in their order.</summary>
    public static IEnumerable<FrameworkElement> Cards(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is Border border && Glass.GetIsCard(border))
            {
                yield return border;
                continue;
            }

            foreach (var card in Cards(child))
            {
                yield return card;
            }
        }
    }

    private static IEasingFunction Frozen(EasingFunctionBase easing)
    {
        easing.Freeze();
        return easing;
    }
}

/// <summary>A number that counts to a new value when it changed a lot, such as when its page opens.</summary>
internal sealed class Counter
{
    private readonly Run _run;
    private readonly DispatcherTimer _steps = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(33) };
    private double? _shown;
    private double _from;
    private double _to;
    private int _digits;
    private long _since;

    public Counter(Run run)
    {
        _run = run;
        _steps.Tick += (_, _) => Step();
    }

    public void Show(double? value, int digits)
    {
        _digits = digits;
        if (value is not { } to)
        {
            _steps.Stop();
            _shown = null;
            _run.Text = "—";
            return;
        }

        // The small changes of a reading would never let it rest.
        var from = _shown ?? 0;
        if (!Motion.On || Math.Abs(to - from) < Math.Max(to, from) * 0.12)
        {
            _steps.Stop();
            Write(to);
            return;
        }

        (_from, _to, _since) = (from, to, Environment.TickCount64);
        _steps.Start();
        Step();
    }

    private void Step()
    {
        var share = Math.Min(1, (Environment.TickCount64 - _since) / 900d);
        Write(_from + ((_to - _from) * (1 - Math.Pow(1 - share, 3))));
        if (share >= 1)
        {
            _steps.Stop();
        }
    }

    private void Write(double value)
    {
        _shown = value;
        _run.Text = value.ToString($"N{_digits}", CultureInfo.InvariantCulture);
    }
}
