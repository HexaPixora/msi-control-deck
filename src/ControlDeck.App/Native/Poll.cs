using System.Windows.Threading;

namespace ControlDeck.App.Native;

/// <summary>Repeats a request while it is wanted. A slow answer is waited for, never asked for twice.</summary>
internal sealed class Poll
{
    private readonly DispatcherTimer _timer;
    private readonly Func<Task> _load;
    private bool _loading;

    public Poll(TimeSpan every, Func<Task> load)
    {
        _load = load;
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = every };
        _timer.Tick += (_, _) => _ = NowAsync();
    }

    public TimeSpan Every
    {
        set => _timer.Interval = value;
    }

    /// <summary>Starts with a request at once, or stops.</summary>
    public void Run(bool on)
    {
        if (on && !_timer.IsEnabled)
        {
            _timer.Start();
            _ = NowAsync();
        }
        else if (!on)
        {
            _timer.Stop();
        }
    }

    public async Task NowAsync()
    {
        if (_loading)
        {
            return;
        }

        _loading = true;
        try
        {
            await _load();
        }
        finally
        {
            _loading = false;
        }
    }
}
