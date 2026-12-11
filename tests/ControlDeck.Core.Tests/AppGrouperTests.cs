using ControlDeck.Core.Models;

namespace ControlDeck.Core.Tests;

public class AppGrouperTests
{
    private const string Windows = @"C:\WINDOWS";
    private const long Mb = 1024 * 1024;

    private static ProcessSample Proc(int pid, string name, string? path, long privateMb, string? description = null) =>
        new(pid, name, path, description, "Vendor", privateMb * Mb, privateMb * Mb);

    [Fact]
    public void Processes_with_the_same_executable_become_one_app()
    {
        var apps = AppGrouper.Group(
            [
                Proc(10, "firefox", @"C:\Program Files\Mozilla Firefox\firefox.exe", 300, "Firefox"),
                Proc(11, "firefox", @"C:\Program Files\Mozilla Firefox\firefox.exe", 200, "Firefox"),
                Proc(20, "Code", @"C:\Apps\Code.exe", 100, "Visual Studio Code"),
            ],
            [],
            Windows);

        Assert.Equal(2, apps.Count);
        var firefox = apps[0];
        Assert.Equal("Firefox", firefox.Name);
        Assert.Equal(2, firefox.ProcessCount);
        Assert.Equal(500 * Mb, firefox.PrivateBytes);
        Assert.Equal([10, 11], firefox.Pids);
    }

    [Fact]
    public void Apps_are_sorted_by_memory_descending()
    {
        var apps = AppGrouper.Group(
            [Proc(1, "small", @"C:\a\small.exe", 5), Proc(2, "big", @"C:\a\big.exe", 900)],
            [],
            Windows);

        Assert.Equal(["big", "small"], apps.Select(a => a.Name));
    }

    [Fact]
    public void Services_are_attached_to_the_app_that_hosts_them()
    {
        var apps = AppGrouper.Group(
            [Proc(40, "NahimicService", @"C:\Program Files\Nahimic\NahimicService.exe", 20)],
            [new ServiceInfo("NahimicService", "Nahimic service", "Auto", 40, null, null)],
            Windows);

        Assert.Equal(["NahimicService"], apps[0].Services);
    }

    [Theory]
    [InlineData("svchost", @"C:\WINDOWS\System32\svchost.exe")]
    [InlineData("lsass", null)]
    [InlineData("MsMpEng", @"C:\ProgramData\Microsoft\Windows Defender\Platform\4.18\MsMpEng.exe")]
    [InlineData("notepad", @"c:\windows\notepad.exe")]
    public void Windows_and_security_processes_are_protected(string name, string? path)
    {
        var apps = AppGrouper.Group([Proc(1, name, path, 10)], [], Windows);

        Assert.True(apps[0].IsProtected);
    }

    [Fact]
    public void Ordinary_apps_are_not_protected_and_the_agent_itself_is()
    {
        const string agent = @"D:\ControlDeck\ControlDeck.Agent.exe";
        var apps = AppGrouper.Group(
            [Proc(1, "Slack", @"C:\Apps\Slack.exe", 50), Proc(2, "ControlDeck.Agent", agent, 10)],
            [],
            Windows,
            alsoProtectedPaths: [agent]);

        Assert.False(apps.Single(a => a.Name == "Slack").IsProtected);
        Assert.True(apps.Single(a => a.Name == "ControlDeck.Agent").IsProtected);
    }

    [Fact]
    public void Process_without_a_readable_path_falls_back_to_its_name()
    {
        var apps = AppGrouper.Group([Proc(1, "mystery", null, 10), Proc(2, "mystery", null, 10)], [], Windows);

        Assert.Single(apps);
        Assert.Equal("mystery", apps[0].Key);
        Assert.True(apps[0].IsProtected);
    }
}
