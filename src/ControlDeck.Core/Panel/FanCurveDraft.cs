using ControlDeck.Core.Firmware;

namespace ControlDeck.Core.Panel;

/// <summary>
/// The fan curve as the user drags it, before anything is written.
/// The agent checks every speed again.
/// </summary>
public static class FanCurveDraft
{
    /// <summary>Bottom of the chart's scale. Every factory speed is above it.</summary>
    public const int Floor = 30;

    /// <summary>Starting points. They only move the steps; nothing is written until Apply.</summary>
    public static IReadOnlyList<(string Label, int[] Speeds)> Presets { get; } =
    [
        ("Factory", [.. FanCurve.Factory]),
        ("Mild", [40, 45, 50, 60, 68, 76]),
        ("Cooler", [45, 50, 58, 68, 76, 85]),
        ("Coolest", [60, 68, 76, 85, 92, 100]),
    ];

    public static bool Same(IReadOnlyList<int>? a, IReadOnlyList<int>? b) => a is not null && b is not null && a.SequenceEqual(b);

    /// <summary>Which step the fan is on at this temperature.</summary>
    public static int StepAt(IReadOnlyList<int> temperatures, int celsius) =>
        Enumerable.Range(0, temperatures.Count).LastOrDefault(i => celsius >= temperatures[i]);

    /// <summary>Moves one step and takes its neighbours along, so the speeds never fall as the temperature rises.</summary>
    public static int[] Move(IReadOnlyList<int> speeds, int index, int value, IReadOnlyList<int> factory, int max)
    {
        var next = Math.Min(max, Math.Max(factory[index], value));
        return [.. speeds.Select((speed, i) => i == index ? next : i > index ? Math.Max(speed, next) : Math.Max(factory[i], Math.Min(speed, next)))];
    }

    /// <summary>The speeds drawn: what the user is dragging, else the saved curve, else the factory one.</summary>
    public static IReadOnlyList<int> Shown(FanCurveStatus curve, IReadOnlyList<int>? draft) => draft ?? curve.Saved ?? curve.Factory;

    public static FanCurveState State(FanCurveStatus curve)
    {
        var running = curve.On && Same(curve.Live, curve.Saved);
        return !curve.Available ? FanCurveState.NotRead
            : curve.Table == "unknown" && curve.Live is not null ? FanCurveState.Foreign
            : curve.Saved is not null && !running ? FanCurveState.Lost
            : curve.On && curve.Saved is null ? FanCurveState.Orphan
            : running ? FanCurveState.On
            : FanCurveState.Off;
    }

    public static string Summary(FanCurveState state) => state switch
    {
        FanCurveState.NotRead => "Not read",
        FanCurveState.Foreign => "Set by another program",
        FanCurveState.Lost => "Not running",
        FanCurveState.Orphan => "On, not saved",
        FanCurveState.On => "On",
        _ => "Automatic",
    };

    /// <summary>What is wrong and what to do about it, or null.</summary>
    public static string? Problem(FanCurveStatus curve) => State(curve) switch
    {
        FanCurveState.Foreign => $"The laptop holds fan speeds this app did not set ({string.Join(", ", curve.Live!)}%), perhaps from MSI Center. Choose Back to automatic first. That replaces them with the factory speeds.",
        FanCurveState.Lost => "Your curve is saved, but the fan is not following it. Apply it again, or go back to automatic.",
        FanCurveState.Orphan => "The fan follows a curve that is not saved here. Apply one, or go back to automatic.",
        _ => null,
    };

    public static bool CanReset(FanCurveStatus curve) => curve.Available && (curve.On || curve.Saved is not null || curve.Table != "factory");

    public static bool CanApply(FanCurveStatus curve, IReadOnlyList<int> shown) =>
        curve.Available && State(curve) != FanCurveState.Foreign && !Same(shown, curve.Factory) && !(State(curve) == FanCurveState.On && Same(shown, curve.Saved));
}

public enum FanCurveState
{
    NotRead,
    Off,
    On,

    /// <summary>The controller holds speeds Control Deck did not set.</summary>
    Foreign,

    /// <summary>A saved curve the fan is not following.</summary>
    Lost,

    /// <summary>The fan follows a curve that is not saved here.</summary>
    Orphan,
}
