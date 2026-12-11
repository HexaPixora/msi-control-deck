namespace ControlDeck.Core.Power;

/// <summary>
/// Evens out a battery's charge or discharge rate, which Windows reports as a
/// momentary figure that swings with every change in load (30 to 50 W within
/// seconds on this laptop). An exponential average over <paramref name="timeConstant"/>,
/// weighted by the time between readings, so a repeated cached reading
/// changes nothing. Starts again when the battery switches between charging,
/// discharging and idle, or the rate is unknown.
/// </summary>
public sealed class RateSmoother(TimeSpan timeConstant)
{
    private double? _average;
    private int _direction;
    private DateTimeOffset _at;

    /// <summary>Adds a reading in mW taken at <paramref name="at"/> and returns the averaged rate.</summary>
    public int? Add(int? rateMw, DateTimeOffset at)
    {
        if (rateMw is not { } rate)
        {
            _average = null;
            return null;
        }

        var direction = Math.Sign(rate);
        if (_average is not { } average || direction != _direction)
        {
            _average = rate;
        }
        else
        {
            var seconds = Math.Max(0, (at - _at).TotalSeconds);
            var weight = 1 - Math.Exp(-seconds / timeConstant.TotalSeconds);
            _average = average + weight * (rate - average);
        }

        _direction = direction;
        _at = at;
        return (int)Math.Round(_average.Value, MidpointRounding.AwayFromZero);
    }
}
