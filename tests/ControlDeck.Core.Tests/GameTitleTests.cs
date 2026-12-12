using ControlDeck.Core.GameMode;

namespace ControlDeck.Core.Tests;

public class GameTitleTests
{
    [Theory]
    // The product name wins, without trademark signs or padding.
    [InlineData("Red Dead Redemption 2", "Red Dead Redemption 2", @"D:\Games\Red Dead Redemption 2\RDR2.exe", "Red Dead Redemption 2")]
    [InlineData("Sample® Racer™ \0", null, @"D:\Games\Racer\racer.exe", "Sample Racer")]
    // An engine's own name says nothing, so the description or the folder is used.
    [InlineData("BootstrapPackagedGame", "Sample Quest", @"D:\Games\Quest\Quest.exe", "Sample Quest")]
    [InlineData("Unreal Engine", "", @"D:\Games\TEKKEN 7\TekkenGame\Binaries\Win64\TekkenGame-Win64-Shipping.exe", "TekkenGame")]
    [InlineData(null, null, @"C:\Program Files (x86)\Steam\steamapps\common\The Crew 2\TheCrew2.exe", "The Crew 2")]
    [InlineData("game.exe", null, @"D:\Games\Sample Farm\bin\x64\game.exe", "Sample Farm")]
    // Nothing better than the file name.
    [InlineData(null, null, @"D:\Games\mystery.exe", null)]
    [InlineData(null, null, @"D:\mystery.exe", null)]
    public void The_best_name_is_chosen(string? product, string? description, string path, string? expected) =>
        Assert.Equal(expected, GameTitle.Choose(product, description, path));
}
