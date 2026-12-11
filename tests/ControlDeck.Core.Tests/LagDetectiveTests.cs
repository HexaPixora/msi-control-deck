using ControlDeck.Core.Ipc;
using ControlDeck.Core.Performance;

namespace ControlDeck.Core.Tests;

public class GpuReadingTests
{
    [Fact]
    public void Real_nvidia_smi_line_parses()
    {
        // As printed on the RTX 4050 Laptop with --format=csv,noheader,nounits.
        var reading = GpuReading.Parse("80.17, 12.52, 1605, 29, 0x0000000000000024")!;

        Assert.Equal(80.17, reading.TemperatureC);
        Assert.Equal(12.52, reading.PowerW);
        Assert.Equal(1605, reading.ClockMhz);
        Assert.Equal(29, reading.UtilizationPercent);
        Assert.Equal(GpuClockReasons.SoftwarePowerCap | GpuClockReasons.SoftwareThermal, reading.Reasons);
    }

    [Fact]
    public void Missing_fields_are_null_not_zero()
    {
        var reading = GpuReading.Parse("[N/A], [N/A], 210, [N/A], 0x0000000000000001")!;

        Assert.Null(reading.TemperatureC);
        Assert.Null(reading.PowerW);
        Assert.Equal(210, reading.ClockMhz);
        Assert.Null(reading.UtilizationPercent);
        Assert.Equal(GpuClockReasons.Idle, reading.Reasons);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("No devices were found")]
    [InlineData("1, 2, 3")]
    [InlineData("[N/A], [N/A], [N/A], [N/A], [N/A]")]
    public void Anything_else_is_not_a_reading(string? line) =>
        Assert.Null(GpuReading.Parse(line));

    [Theory]
    [InlineData("0x0000000000000024", 0x24UL)]
    [InlineData("0x24", 0x24UL)]
    [InlineData("24", 0x24UL)]
    [InlineData("0X00000000000000FF", 0xFFUL)]
    public void Reason_bits_parse_from_hex(string text, ulong expected) =>
        Assert.Equal((GpuClockReasons)expected, GpuReading.ParseReasons(text));

    [Theory]
    [InlineData("[N/A]")]
    [InlineData("0x")]
    [InlineData("0x00000000000000000024")]
    [InlineData("zz")]
    public void Bad_reason_text_is_null(string text) =>
        Assert.Null(GpuReading.ParseReasons(text));

    [Theory]
    [InlineData(0x04UL, true, false)]  // software power cap
    [InlineData(0x80UL, true, false)]  // hardware power brake
    [InlineData(0x08UL, false, true)]  // hardware slowdown
    [InlineData(0x20UL, false, true)]  // software thermal
    [InlineData(0x40UL, false, true)]  // hardware thermal
    [InlineData(0x24UL, true, true)]   // what this laptop reports today
    [InlineData(0x01UL, false, false)] // idle
    [InlineData(0x02UL, false, false)] // application clocks
    [InlineData(0x10UL, false, false)] // sync boost
    [InlineData(0x100UL, false, false)] // display clocks
    [InlineData(0x00UL, false, false)]
    public void Reason_bits_decode_to_power_and_thermal(ulong bits, bool power, bool thermal)
    {
        var reasons = (GpuClockReasons)bits;
        Assert.Equal(power, reasons.IsPowerCapped());
        Assert.Equal(thermal, reasons.IsThermalCapped());
    }

    [Fact]
    public void Reason_bits_have_plain_names_in_bit_order() =>
        Assert.Equal(
            ["power cap", "hardware slowdown", "thermal limit", "hardware thermal slowdown", "hardware power brake"],
            ((GpuClockReasons)0xEC).Describe());
}

public class LagAnalyzerTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 11, 20, 0, 0, TimeSpan.Zero);
    private const long Gb = 1024L * 1024 * 1024;

    private static LagSample Sample(
        int second,
        double? cpuC = 80,
        double? limit = 100,
        GpuClockReasons? gpu = GpuClockReasons.None,
        int? gpuUse = 90,
        long usedGb = 8,
        double? faults = 10,
        params ProcessCpu[] top) =>
        new(Start.AddSeconds(second), cpuC, 3000, limit, 40, 70, 40, 2000, gpuUse, gpu, usedGb * Gb, 16 * Gb, faults, top);

    [Fact]
    public void Cpu_share_counts_hot_or_held_back_seconds()
    {
        LagSample[] samples =
        [
            Sample(0, cpuC: 95),             // hot (95 counts)
            Sample(1, cpuC: 94.9),           // fine
            Sample(2, cpuC: 80, limit: 72),  // held back
            Sample(3, cpuC: 96, limit: 80),  // both, counted once
        ];

        var report = LagAnalyzer.Build(samples, "game", Start, Start.AddSeconds(4));

        Assert.Equal(0.75, report.Cpu.ThrottledShare);
        Assert.Equal(0.5, report.Cpu.HotShare);
        Assert.Equal(0.5, report.Cpu.LimitedShare);
        Assert.Equal(96, report.Cpu.MaxTemperatureC);
        Assert.Equal(72, report.Cpu.LowestLimitPercent);
        Assert.Equal(4, report.TotalSeconds);
    }

    [Fact]
    public void Shares_ignore_seconds_without_that_reading()
    {
        LagSample[] samples =
        [
            Sample(0, cpuC: 95, limit: null),
            Sample(1, cpuC: null, limit: null), // no CPU reading at all
            Sample(2, cpuC: 70, limit: null),
            Sample(3, cpuC: null, limit: null),
        ];

        var report = LagAnalyzer.Build(samples, null, Start, Start.AddSeconds(4));

        Assert.Equal(0.5, report.Cpu.ThrottledShare);
        Assert.Equal(0.5, report.Cpu.HotShare);
        Assert.Equal(0, report.Cpu.LimitedShare);
    }

    [Fact]
    public void Gpu_caps_count_only_while_the_gpu_is_busy()
    {
        var capped = GpuClockReasons.SoftwarePowerCap | GpuClockReasons.SoftwareThermal;
        LagSample[] samples =
        [
            Sample(0, gpu: capped, gpuUse: 95),
            Sample(1, gpu: GpuClockReasons.SoftwarePowerCap, gpuUse: 30),
            Sample(2, gpu: capped, gpuUse: 2),     // idle: the bits mean nothing for lag
            Sample(3, gpu: GpuClockReasons.HardwareThermal, gpuUse: null), // use unknown: counted
            Sample(4, gpu: null),                  // no reading: left out
        ];

        var report = LagAnalyzer.Build(samples, null, Start, Start.AddSeconds(5));

        Assert.Equal(0.75, report.Gpu.CappedShare);
        Assert.Equal(0.5, report.Gpu.PowerCapShare);
        Assert.Equal(0.5, report.Gpu.ThermalShare);
    }

    [Fact]
    public void Memory_pressure_is_nearly_full_or_heavy_paging()
    {
        LagSample[] samples =
        [
            Sample(0, usedGb: 15),             // 94% used
            Sample(1, usedGb: 8, faults: 1500), // paging hard
            Sample(2, usedGb: 8, faults: 999),
            Sample(3, usedGb: 14),             // 87.5%: under the line
        ];

        var report = LagAnalyzer.Build(samples, null, Start, Start.AddSeconds(4));

        Assert.Equal(0.5, report.Memory.PressureShare);
        Assert.Equal(15.0 / 16, report.Memory.PeakUsedShare);
        Assert.Equal(1500, report.Memory.PeakHardFaultsPerSecond);
        Assert.Equal(16 * Gb, report.Memory.TotalBytes);
    }

    [Fact]
    public void Worst_minutes_rank_by_share_of_bad_seconds()
    {
        var samples = new List<LagSample>();
        for (var s = 0; s < 180; s++)
        {
            var minute = s / 60;
            samples.Add(minute switch
            {
                0 => Sample(s),                                                   // clean
                1 => Sample(s, cpuC: s % 2 == 0 ? 96 : 80),                       // half the seconds hot
                _ => Sample(s, gpu: GpuClockReasons.SoftwarePowerCap, gpuUse: 99), // every second capped
            });
        }

        var worst = LagAnalyzer.WorstMinutes(samples);

        Assert.Equal(2, worst.Count);
        Assert.Equal(2, worst[0].Minute);
        Assert.Equal(1.0, worst[0].ProblemShare);
        Assert.Equal("gpu", worst[0].MainCause);
        Assert.Equal(1, worst[1].Minute);
        Assert.Equal(0.5, worst[1].ProblemShare);
        Assert.Equal("cpu", worst[1].MainCause);
        Assert.Equal(Start.AddMinutes(1), worst[1].StartsAt);
    }

    [Fact]
    public void Background_use_averages_over_the_session_and_leaves_out_the_game()
    {
        LagSample[] samples =
        [
            Sample(0, top: [new("eldenring", 60), new("firefox", 12), new("Idle", 30)]),
            Sample(1, top: [new("eldenring", 65), new("firefox", 8), new("Code", 2)]),
            Sample(2, top: [new("EldenRing", 62)]),
            Sample(3, top: [new("eldenring", 61), new("Code", 2)]),
        ];

        var top = LagAnalyzer.TopBackground(samples, ["EldenRing.exe"]);

        Assert.Equal([new ProcessUse("firefox", 5), new ProcessUse("Code", 1)], top);
    }

    [Fact]
    public void Findings_give_a_tip_for_each_cause_worst_first()
    {
        var samples = new List<LagSample>();
        for (var s = 0; s < 100; s++)
        {
            samples.Add(Sample(
                s,
                cpuC: s < 40 ? 96 : 85,                                          // 40% hot
                gpu: s < 90 ? GpuClockReasons.SoftwarePowerCap : GpuClockReasons.None, // 90% capped
                usedGb: s < 3 ? 15 : 8,                                          // 3%: under the report line
                top: [new ProcessCpu("firefox", 9)]));
        }

        var report = LagAnalyzer.Build(samples, "game", Start, Start.AddSeconds(100));
        var causes = report.Findings.Select(f => f.Cause).ToArray();

        Assert.Equal(["gpu-power", "cpu-heat", "background"], causes);
        var heat = report.Findings.Single(f => f.Cause == "cpu-heat");
        Assert.Equal("high", heat.Severity);
        Assert.Equal("CPU was at 95 °C or more for 40% of the session.", heat.Message);
        Assert.Contains("cooling stand", heat.Tip);
        Assert.All(report.Findings, f => Assert.False(string.IsNullOrWhiteSpace(f.Tip)));
    }

    [Fact]
    public void A_clean_session_has_no_findings()
    {
        var samples = Enumerable.Range(0, 60).Select(s => Sample(s)).ToArray();

        var report = LagAnalyzer.Build(samples, null, Start, Start.AddSeconds(60));

        Assert.Empty(report.Findings);
        Assert.Empty(report.WorstMinutes);
        Assert.Equal(0, report.Cpu.ThrottledShare);
    }

    [Fact]
    public void An_empty_recording_does_not_divide_by_zero()
    {
        var report = LagAnalyzer.Build([], null, Start, Start);

        Assert.Equal(0, report.SampleCount);
        Assert.False(report.Cpu.Available);
        Assert.False(report.Gpu.Available);
        Assert.Empty(report.Findings);
    }

    [Theory]
    [InlineData(0.30, "high")]
    [InlineData(0.29, "medium")]
    [InlineData(0.10, "medium")]
    [InlineData(0.09, "low")]
    public void Severity_follows_the_share(double share, string expected) =>
        Assert.Equal(expected, LagAnalyzer.Severity(share));
}

public class GameListTests
{
    [Fact]
    public void Names_are_normalised_and_deduplicated() =>
        Assert.Equal(["eldenring", "cs2"], GameList.Parse("""["EldenRing.exe", " cs2 ", "eldenring", ""]"""));

    [Theory]
    [InlineData("""["C:\\Games\\game.exe"]""")]
    [InlineData("""["*.exe"]""")]
    [InlineData("""["a\"b"]""")]
    [InlineData("""[1]""")]
    [InlineData("""{"game": "x"}""")]
    [InlineData("not json")]
    [InlineData(null)]
    public void Anything_but_plain_names_is_refused(string? json) =>
        Assert.Null(GameList.Parse(json));

    [Fact]
    public void Too_many_games_are_refused()
    {
        var json = "[" + string.Join(",", Enumerable.Range(0, GameList.MaxGames + 1).Select(i => $"\"g{i}\"")) + "]";
        Assert.Null(GameList.Parse(json));
    }

    [Fact]
    public void A_running_game_is_found_by_process_name() =>
        Assert.Equal("cs2", GameList.FindRunning(["explorer", "CS2", "Code"], ["eldenring", "cs2"]));

    [Fact]
    public void Nothing_is_found_with_an_empty_list() =>
        Assert.Null(GameList.FindRunning(["explorer"], []));

    [Fact]
    public void Recorder_commands_that_write_files_are_tray_only()
    {
        Assert.Contains(AgentProtocol.LagStart, AgentProtocol.ChangeCommands);
        Assert.Contains(AgentProtocol.LagStop, AgentProtocol.ChangeCommands);
        Assert.Contains(AgentProtocol.LagGamesSet, AgentProtocol.ChangeCommands);
        Assert.Contains(AgentProtocol.LagStatus, AgentProtocol.ReadCommands);
        Assert.Contains(AgentProtocol.CoolingCheck, AgentProtocol.ReadCommands);
    }
}

public class CoolingCheckTests
{
    private static CoolingReading R(double? cpu, double? busy, double? gpu, int? gpuUse) => new(cpu, busy, gpu, gpuUse);

    [Fact]
    public void Hot_at_light_load_needs_service()
    {
        // Today's readings on this laptop: CPU 95 °C at 10% busy, GPU 76 °C at 2%.
        var result = CoolingCheck.Evaluate([R(95, 10, 76, 2), R(95, 8, 76, 1), R(94, 12, 77, 2)]);

        Assert.Equal(CoolingVerdict.NeedsService, result.Verdict);
        Assert.True(result.CpuTooHot);
        Assert.True(result.GpuTooHot);
        Assert.Contains("thermal paste", result.Tip);
    }

    [Fact]
    public void Only_the_gpu_hot_is_still_flagged()
    {
        var result = CoolingCheck.Evaluate([R(60, 5, 72, 0)]);

        Assert.Equal(CoolingVerdict.NeedsService, result.Verdict);
        Assert.False(result.CpuTooHot);
        Assert.True(result.GpuTooHot);
    }

    [Fact]
    public void Limits_are_exclusive()
    {
        Assert.Equal(CoolingVerdict.Healthy, CoolingCheck.Evaluate([R(85, 5, 70, 0)]).Verdict);
    }

    [Fact]
    public void A_busy_laptop_is_not_judged()
    {
        Assert.Equal(CoolingVerdict.Busy, CoolingCheck.Evaluate([R(95, 60, 60, 0)]).Verdict);
        Assert.Equal(CoolingVerdict.Busy, CoolingCheck.Evaluate([R(70, 5, 80, 95)]).Verdict);
    }

    [Fact]
    public void One_spike_does_not_decide_it()
    {
        var result = CoolingCheck.Evaluate([R(70, 5, 50, 0), R(99, 5, 50, 0), R(72, 5, 50, 0)]);

        Assert.Equal(CoolingVerdict.Healthy, result.Verdict);
        Assert.Equal(72, result.CpuTemperatureC);
    }

    [Fact]
    public void No_gpu_reading_judges_the_cpu_alone()
    {
        var result = CoolingCheck.Evaluate([R(88, 5, null, null)]);

        Assert.Equal(CoolingVerdict.NeedsService, result.Verdict);
        Assert.Null(result.GpuTemperatureC);
    }

    [Fact]
    public void No_temperatures_is_unknown() =>
        Assert.Equal(CoolingVerdict.Unknown, CoolingCheck.Evaluate([R(null, 5, null, 0)]).Verdict);

    [Fact]
    public void Median_of_an_even_count_is_the_middle_average() =>
        Assert.Equal(2.5, CoolingCheck.Median([4, 1, null, 2, 3]));
}
