using System.Text.Json;
using ControlDeck.Core.GameMode;
using ControlDeck.Core.Panel;
using ControlDeck.Core.Performance;

namespace ControlDeck.Core.Tests;

/// <summary>Shortcuts, the tray icon's text and the full fan speed switch.</summary>
public class QuickControlsTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);

    private static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement;

    private static HistorySample Sample(double? cpu, double? gpu, double? fan, int secondsAgo = 1) =>
        new(Now.AddSeconds(-secondsAgo), cpu, gpu, null, fan, null, null, null);

    [Theory]
    [InlineData("Ctrl+Alt+1")]
    [InlineData("Ctrl+Shift+F12")]
    [InlineData("Alt+Shift+Q")]
    [InlineData("Ctrl+Alt+Shift+Num7")]
    public void A_shortcut_reads_back_what_it_writes(string text) => Assert.Equal(text, Shortcut.Parse(text)?.ToString());

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Ctrl+C")]
    [InlineData("F5")]
    [InlineData("Ctrl+Alt+")]
    [InlineData("Ctrl+Alt+Delete")]
    [InlineData("Ctrl+Ctrl+A")]
    [InlineData("Win+Alt+Shift+A")]
    public void Keys_other_programs_need_are_not_a_shortcut(string? text) => Assert.Null(Shortcut.Parse(text));

    [Fact]
    public void Every_profile_and_full_fan_speed_can_have_a_shortcut_and_none_has_one_at_first()
    {
        var actions = PanelSettings.Parse(Json("{}")).Shortcuts;
        Assert.Equal(["profile:performance", "profile:balanced", "profile:quiet", "full-fan", "game-overlay"], actions.Select(a => a.Id));
        Assert.All(actions, a => Assert.Null(a.Keys));
        Assert.Equal("quiet", actions[2].ProfileId);
        Assert.Null(actions[3].ProfileId);
    }

    [Fact]
    public void A_saved_shortcut_is_found_again_and_can_be_taken_away()
    {
        var keys = new Shortcut(true, true, false, 'P');
        var saved = Json(SettingsEdit.SetShortcut(Json("""{"theme":"light"}"""), "profile:performance", keys));
        Assert.Equal("light", PanelSettings.Parse(saved).Theme);
        Assert.Equal(keys, PanelSettings.Parse(saved).Shortcuts[0].Keys);
        Assert.Null(PanelSettings.Parse(Json(SettingsEdit.SetShortcut(saved, "profile:performance", null))).Shortcuts[0].Keys);
    }

    [Theory]
    [InlineData("""{"shortcuts":5}""")]
    [InlineData("""{"shortcuts":{"full-fan":7}}""")]
    [InlineData("""{"shortcuts":{"full-fan":"Ctrl+C","profile:gone":"Ctrl+Alt+1"}}""")]
    public void Damaged_shortcuts_are_left_out(string settings) => Assert.All(PanelSettings.Parse(Json(settings)).Shortcuts, a => Assert.Null(a.Keys));

    [Fact]
    public void The_same_keys_work_for_one_action_only()
    {
        var actions = PanelSettings.Parse(Json("""{"shortcuts":{"full-fan":"Ctrl+Alt+1","profile:quiet":"Ctrl+Alt+1"}}""")).Shortcuts;
        Assert.Equal(["profile:quiet"], actions.Where(a => a.Keys is not null).Select(a => a.Id));

        var keys = actions[2].Keys!;
        Assert.Equal("Ctrl+Alt+1 is already used for Quiet.", actions[3].Problem(keys, actions));
        Assert.Null(actions[2].Problem(keys, actions));
        Assert.StartsWith("Hold two", actions[3].Problem(new Shortcut(true, false, false, 'C'), actions));
    }

    [Fact]
    public void Removing_a_profile_removes_its_shortcut()
    {
        var root = Json(SettingsEdit.AddProfile(Json("{}"), new GameProfile("custom-1", "Film", "low-power", "off", "60")));
        root = Json(SettingsEdit.SetShortcut(root, ShortcutAction.ForProfile("custom-1"), Shortcut.Parse("Ctrl+Alt+F")));
        Assert.Equal("Ctrl+Alt+F", PanelSettings.Parse(root).Shortcuts.Single(a => a.Name == "Film").Keys?.ToString());
        Assert.DoesNotContain("custom-1", SettingsEdit.RemoveProfile(root, "custom-1"));
    }

    [Theory]
    [InlineData("off", null, "max")]
    [InlineData("auto", null, "max")]
    [InlineData("max", "auto", "auto")]
    [InlineData("max", "off", "off")]
    [InlineData("max", null, "off")]
    public void Full_fan_speed_goes_on_and_back_to_what_was_set(string now, string? before, string expected) =>
        Assert.Equal(expected, PanelChoices.ToggleFullFan(now, before));

    [Fact]
    public void Full_fan_speed_from_auto_and_back_sends_only_known_commands()
    {
        var agent = new SampleAgent();
        void Set(string cooling)
        {
            foreach (var step in PanelChoices.SetCooling(cooling, agent.Status()))
            {
                agent.Answer(step.Command, step.Arg);
            }
        }

        Set("auto");
        Set(PanelChoices.ToggleFullFan(PanelChoices.CurrentCooling(agent.Status()), null));
        Assert.Equal("max", PanelChoices.CurrentCooling(agent.Status()));
        Set(PanelChoices.ToggleFullFan(PanelChoices.CurrentCooling(agent.Status()), "auto"));
        Assert.Equal("auto", PanelChoices.CurrentCooling(agent.Status()));
        Assert.All(agent.Asked, a => Assert.Contains(a.Split(' ')[0], new[] { "auto-boost-set", "cooler-boost" }));
    }

    [Fact]
    public void The_tray_icon_shows_temperatures_and_fan()
    {
        Assert.Equal("Control Deck for MSI\nCPU 71 °C · GPU 45 °C\nFan 3,120 rpm", TrayText.Tooltip(Sample(71.4, 45, 3120), null, Now));
        Assert.Equal("Control Deck for MSI\nCPU 71 °C\nFan off\nGame Mode: FarCry3", TrayText.Tooltip(Sample(71, null, 0), "FarCry3", Now));
    }

    [Fact]
    public void Old_or_missing_readings_are_not_shown_as_new()
    {
        Assert.Equal("Control Deck for MSI", TrayText.Tooltip(Sample(71, 45, 3120, secondsAgo: 60), null, Now));
        Assert.Equal("Control Deck for MSI", TrayText.Tooltip(null, null, Now));
        Assert.Equal("Control Deck for MSI", TrayText.Tooltip(Sample(null, null, null), null, Now));
    }

    [Fact]
    public void The_tray_text_fits_what_windows_shows() =>
        Assert.Equal(TrayText.MaxLength, TrayText.Tooltip(Sample(71, 45, 3120), new string('x', 200), Now).Length);
}

/// <summary>What a second start of the app may ask the running one for.</summary>
public class AppRequestTests
{
    [Theory]
    [InlineData("--page games", "page games")]
    [InlineData("--profile quiet", "profile quiet")]
    [InlineData("--profile custom-1765650000000", "profile custom-1765650000000")]
    [InlineData("", "show")]
    [InlineData("--page", "show")]
    [InlineData("--page nowhere", "show")]
    [InlineData("--unknown", "show")]
    public void A_start_asks_for_a_page_a_profile_or_the_window(string args, string expected)
    {
        var request = AppRequest.FromArgs(args.Split(' '));
        Assert.Equal(expected, request.ToString());
        Assert.Equal(request, AppRequest.Parse(request.ToString()));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("profile")]
    [InlineData("profile ")]
    [InlineData("profile a b")]
    [InlineData("profile \"x")]
    [InlineData("profile --page")]
    [InlineData("cooler-boost on")]
    public void Anything_else_is_refused(string? line) => Assert.Null(AppRequest.Parse(line));

    [Fact]
    public void A_long_line_is_refused() => Assert.Null(AppRequest.Parse("profile " + new string('a', 200)));

    [Fact]
    public void Built_in_profiles_can_be_in_the_taskbar_menu() => Assert.All(GameProfile.BuiltIn, p => Assert.True(AppRequest.IsPlain(p.Id)));
}
