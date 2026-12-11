using System.Globalization;

namespace ControlDeck.Core.Firmware;

/// <summary>
/// The custom fan curve: six speeds against six temperatures the controller
/// fixes itself. Read on the target laptop on 2026-12-12 (Get_Fan and
/// Get_Temperature, sub-feature 1) and the same as the copy MSI Center saved.
/// MSI's own sliders run from 0 to 150 with no minimum. Control Deck is
/// stricter: never below the factory speed of a step, never above 100%, and
/// never slower at a higher temperature.
/// </summary>
public static class FanCurve
{
    public const int Steps = 6;
    public const int MaxSpeed = 100;

    /// <summary>From this temperature on, each step's speed applies. Fixed in the controller; Control Deck never writes them.</summary>
    public static readonly IReadOnlyList<int> Temperatures = [0, 51, 58, 65, 73, 78];

    /// <summary>The speeds the laptop leaves the factory with, in percent.</summary>
    public static readonly IReadOnlyList<int> Factory = [38, 40, 45, 54, 60, 68];

    /// <summary>What is wrong with the speeds, or null when they may be written.</summary>
    public static string? Problem(IReadOnlyList<int>? speeds)
    {
        if (speeds is null || speeds.Count != Steps)
        {
            return $"a fan curve needs {Steps} speeds";
        }

        for (var i = 0; i < Steps; i++)
        {
            if (speeds[i] < Factory[i] || speeds[i] > MaxSpeed)
            {
                return $"the speed from {Temperatures[i]} °C must be {Factory[i]} to {MaxSpeed}%, not {speeds[i]}%";
            }

            if (i > 0 && speeds[i] < speeds[i - 1])
            {
                return $"the speed from {Temperatures[i]} °C may not be lower than the step before it";
            }
        }

        return null;
    }

    /// <summary>"38,40,45,54,60,68" as speeds. Null for anything else, including speeds that are not allowed.</summary>
    public static int[]? Parse(string? text)
    {
        var parts = (text ?? "").Split(',');
        if (parts.Length != Steps)
        {
            return null;
        }

        var speeds = new int[Steps];
        for (var i = 0; i < Steps; i++)
        {
            if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out speeds[i]))
            {
                return null;
            }
        }

        return Problem(speeds) is null ? speeds : null;
    }

    public static string Format(IEnumerable<int> speeds) =>
        string.Join(',', speeds.Select(speed => speed.ToString(CultureInfo.InvariantCulture)));

    public static bool IsFactory(IEnumerable<int> speeds) => speeds.SequenceEqual(Factory);
}

/// <summary>The controller's fan speed table exactly as Get_Fan returned it: byte 0 is the status, bytes 2 to 7 the speeds.</summary>
public sealed class FanTable
{
    public const int FirstSpeed = 2;

    private readonly byte[] _reply;

    public FanTable(byte[] reply)
    {
        if (reply.Length != FirmwareMap.PackageSize)
        {
            throw new FirmwareException($"The fan table has {reply.Length} bytes, expected {FirmwareMap.PackageSize}.");
        }

        _reply = [.. reply];
        Speeds = [.. reply.Skip(FirstSpeed).Take(FanCurve.Steps).Select(b => (int)b)];
    }

    public IReadOnlyList<int> Speeds { get; }

    public byte this[int index] => _reply[index];

    public bool IsFactory => FanCurve.IsFactory(Speeds);

    /// <summary>
    /// The Set_Fan package for new speeds, built as MSI does: the table just
    /// read, with byte 0 naming the fan and only the six speeds replaced. The
    /// other bytes are not zero on this laptop (byte 1 = 3C, byte 8 = 4E) and
    /// nobody documents them, so they go back as they came.
    /// </summary>
    public byte[] PackageFor(IReadOnlyList<int> speeds)
    {
        byte[] package = [.. _reply];
        package[0] = FirmwareMap.CpuFanTable;
        for (var i = 0; i < FanCurve.Steps; i++)
        {
            package[FirstSpeed + i] = checked((byte)speeds[i]);
        }

        return package;
    }
}

public enum FanCurveOutcome
{
    /// <summary>Refused before anything was written; the fan works as it did.</summary>
    Unchanged,

    /// <summary>The curve is in the controller and followed.</summary>
    CurveOn,

    /// <summary>Factory speeds and automatic control, read back.</summary>
    Automatic,

    /// <summary>A write failed and going back to automatic could not be confirmed.</summary>
    Unconfirmed,
}

public sealed record FanCurveResult(FanCurveOutcome Outcome, FirmwareWriteResult Write);

/// <summary>The fan curve as the panel shows it. Reads only.</summary>
/// <param name="Live">The speeds in the controller now, or null when not read.</param>
/// <param name="On">The controller follows its table instead of its automatic control (0xD4 bit 7).</param>
/// <param name="Saved">The curve Control Deck keeps on, or null when the user has it off.</param>
/// <param name="Table">"factory", "control-deck" or "unknown": whose speeds the live table holds.</param>
public sealed record FanCurveStatus(
    bool Available,
    string? Error,
    IReadOnlyList<int> Temperatures,
    IReadOnlyList<int> Factory,
    int MaxSpeed,
    IReadOnlyList<int>? Live,
    bool On,
    IReadOnlyList<int>? Saved,
    string? Table)
{
    public static FanCurveStatus Missing(string error, KeptSettings kept) =>
        new(false, error, FanCurve.Temperatures, FanCurve.Factory, FanCurve.MaxSpeed, null, false, kept.FanSpeeds, null);

    public static FanCurveStatus For(FanTable table, byte fanModeRaw, KeptSettings kept) => new(
        true,
        null,
        FanCurve.Temperatures,
        FanCurve.Factory,
        FanCurve.MaxSpeed,
        table.Speeds,
        (fanModeRaw & FirmwareMap.FanCurveBit) != 0,
        kept.FanSpeeds,
        table.IsFactory ? "factory" : kept.KnownFanTables.Contains(FanCurve.Format(table.Speeds)) ? "control-deck" : "unknown");
}
