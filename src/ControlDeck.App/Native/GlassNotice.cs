using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using ControlDeck.Core.Panel;

namespace ControlDeck.App.Native;

/// <summary>
/// A notification of the app's own, in its look, above the corner of the
/// taskbar. It takes no focus. Its time runs only while somebody is at the
/// laptop and the mouse is not on it, so nothing is missed by being away.
/// </summary>
internal sealed class GlassNotice : GlassWindow
{
    private const double Wide = 372;
    private static readonly TimeSpan Away = TimeSpan.FromSeconds(20);
    private static readonly List<GlassNotice> Shown = [];

    private readonly DispatcherTimer _clock = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly Action<string> _chosen;
    private readonly TextBlock _title;
    private TimeSpan _left;
    private bool _leaving;

    /// <param name="chosen">Gets the pressed button's key, or "" for the card itself.</param>
    public GlassNotice(
        PanelSettings settings, string? mode, string glyph, Tone tone, NoticeText words, IReadOnlyList<(string Key, string Label)> buttons, Action<string> chosen, TimeSpan lasts)
        : base(quiet: true)
    {
        (_chosen, _left) = (chosen, lasts);
        Title = Updater.AppName;
        Dress(settings, mode);

        var icon = Ui.Glyph(glyph, 17, tone.Key("Brand"));
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        var tile = new Border { Width = 38, Height = 38, CornerRadius = new CornerRadius(12), VerticalAlignment = VerticalAlignment.Top, Child = icon }.In(tone == Tone.Normal ? "Muted" : tone.Key("") + "Soft");
        var app = Ui.Note(Updater.AppName);
        app.FontSize = 11;
        _title = new TextBlock { Text = words.Title, FontSize = 14, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        var text = new TextBlock { Text = words.Text, TextWrapping = TextWrapping.Wrap, MaxHeight = 110, TextTrimming = TextTrimming.CharacterEllipsis };
        text.Colour("MutedText");
        var close = Ui.IconButton("", "Close", () => Leave("close"), 26);
        close.VerticalAlignment = VerticalAlignment.Top;

        var main = new DockPanel();
        main.Children.Add(tile.Docked(Dock.Left).Placed(right: 13));
        main.Children.Add(close.Docked(Dock.Right).Placed(8, -5, -6));
        main.Children.Add(Ui.Stack(app, _title.Placed(top: 1), text.Placed(top: 3)));
        var all = Ui.Stack(main);

        // "Close" is the cross in the corner already.
        var offered = buttons.Where(b => b.Key != "close").ToArray();
        if (offered.Length > 0)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            foreach (var (key, label) in offered.Reverse())
            {
                row.Children.Add(Ui.Button(label, () => Leave(key), key == offered[0].Key ? "PrimaryButton" : "OutlineButton").Placed(left: 8));
            }

            all.Children.Add(row.Placed(top: 13));
        }

        var card = new Border { Width = Wide, Padding = new Thickness(16, 14, 16, 15), Background = Brushes.Transparent, Child = all, Cursor = Cursors.Hand };
        card.MouseLeftButtonUp += (_, _) => Leave("");
        Pane.Children.Add(card);
        _clock.Tick += (_, _) => Count();
    }

    /// <summary>Shows it above the ones already there.</summary>
    public void Present()
    {
        Opacity = 0;
        Show();
        UpdateLayout();
        Shown.Add(this);
        Stack();
        Enter(40, 0);
        _clock.Start();

        // A screen reader says it without the focus moving there.
        UIElementAutomationPeer.CreatePeerForElement(_title)?.RaiseNotificationEvent(
            AutomationNotificationKind.Other, AutomationNotificationProcessing.ImportantMostRecent, _title.Text, "ControlDeckNotice");
    }

    /// <summary>Takes it away without an answer.</summary>
    public void Withdraw() => Leave(null);

    private static void Stack()
    {
        var area = SystemParameters.WorkArea;
        var bottom = area.Bottom - 12;
        foreach (var notice in Shown)
        {
            notice.Left = area.Right - notice.ActualWidth + Room - 12;
            notice.Top = bottom - notice.ActualHeight + Room;
            bottom = notice.Top + Room - 10;
        }
    }

    private static TimeSpan Idle()
    {
        var last = new LastInput { Size = (uint)Marshal.SizeOf<LastInput>() };
        return GetLastInputInfo(ref last) ? TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - last.Time)) : TimeSpan.Zero;
    }

    private void Count()
    {
        if (IsMouseOver || Idle() > Away)
        {
            return;
        }

        _left -= _clock.Interval;
        if (_left <= TimeSpan.Zero)
        {
            Leave(null);
        }
    }

    private void Leave(string? key)
    {
        if (_leaving)
        {
            return;
        }

        _leaving = true;
        _clock.Stop();
        Shown.Remove(this);
        Stack();
        if (Moves)
        {
            var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(180));
            fade.Completed += (_, _) => Close();
            BeginAnimation(OpacityProperty, fade);
        }
        else
        {
            Close();
        }

        if (key is not null)
        {
            _chosen(key);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInput
    {
        public uint Size;
        public uint Time;
    }

    [DllImport("user32.dll")]
    private static extern bool GetLastInputInfo(ref LastInput last);
}
