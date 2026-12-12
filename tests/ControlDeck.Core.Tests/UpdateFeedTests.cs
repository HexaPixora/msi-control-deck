using ControlDeck.Core.Updates;

namespace ControlDeck.Core.Tests;

public class UpdateFeedTests
{
    private const string Hash = "9f86d081884c7d659a2feaa0c55ad015a3bf4f1b2b0b822cd15d6c15b0f00a08";

    private static string Release(
        string tag = "v0.8.0",
        string name = "ControlDeckSetup-0.8.0.exe",
        string url = "https://github.com/HexaPixora/msi-control-deck/releases/download/v0.8.0/ControlDeckSetup-0.8.0.exe",
        string? digest = "sha256:" + Hash,
        long size = 3_200_000,
        bool draft = false,
        bool prerelease = false) =>
        $$"""
        {
          "tag_name": "{{tag}}", "draft": {{(draft ? "true" : "false")}}, "prerelease": {{(prerelease ? "true" : "false")}},
          "body": "Notes",
          "assets": [
            { "name": "notes.txt", "browser_download_url": "https://github.com/HexaPixora/msi-control-deck/releases/download/v0.8.0/notes.txt", "size": 10, "digest": "sha256:{{Hash}}" },
            { "name": "{{name}}", "browser_download_url": "{{url}}", "size": {{size}}, "digest": {{(digest is null ? "null" : $"\"{digest}\"")}} }
          ]
        }
        """;

    [Fact]
    public void Reads_version_url_hash_and_size()
    {
        var info = UpdateFeed.Parse(Release());

        Assert.NotNull(info);
        Assert.Equal("0.8.0", info.Version);
        Assert.Equal(Hash, info.Sha256);
        Assert.Equal(3_200_000, info.SizeBytes);
        Assert.EndsWith("ControlDeckSetup-0.8.0.exe", info.DownloadUrl);
    }

    [Fact]
    public void Reads_the_version_from_a_prefixed_tag() =>
        Assert.Equal("1.2.3", UpdateFeed.Parse(Release(tag: "msi-control-deck-v1.2.3"))!.Version);

    [Fact]
    public void Refuses_a_download_from_anywhere_else()
    {
        Assert.Null(UpdateFeed.Parse(Release(url: "https://example.com/ControlDeckSetup-0.8.0.exe")));
        Assert.Null(UpdateFeed.Parse(Release(url: "https://github.com/someone-else/msi-control-deck/releases/download/v0.8.0/ControlDeckSetup-0.8.0.exe")));
        Assert.Null(UpdateFeed.Parse(Release(url: "http://github.com/HexaPixora/msi-control-deck/releases/download/v0.8.0/ControlDeckSetup-0.8.0.exe")));
    }

    [Fact]
    public void Refuses_a_release_without_a_checksum_or_with_a_wrong_file()
    {
        Assert.Null(UpdateFeed.Parse(Release(digest: null)));
        Assert.Null(UpdateFeed.Parse(Release(digest: "md5:abc")));
        Assert.Null(UpdateFeed.Parse(Release(name: "setup.exe")));
        Assert.Null(UpdateFeed.Parse(Release(size: 0)));
        Assert.Null(UpdateFeed.Parse(Release(size: UpdateFeed.MaxSizeBytes + 1)));
    }

    [Fact]
    public void Refuses_drafts_prereleases_and_broken_answers()
    {
        Assert.Null(UpdateFeed.Parse(Release(draft: true)));
        Assert.Null(UpdateFeed.Parse(Release(prerelease: true)));
        Assert.Null(UpdateFeed.Parse("""{"message":"Not Found"}"""));
        Assert.Null(UpdateFeed.Parse("not json"));
    }

    [Theory]
    [InlineData("0.8.0", "0.7.1", true)]
    [InlineData("0.10.0", "0.9.0", true)]
    [InlineData("0.7.1", "0.7.1", false)]
    [InlineData("0.7.0", "0.7.1", false)]
    [InlineData("garbage", "0.7.1", false)]
    public void Compares_versions_by_number(string candidate, string current, bool newer) =>
        Assert.Equal(newer, UpdateFeed.IsNewer(candidate, current));

    [Fact]
    public void A_failed_check_is_not_kept_and_a_refusal_is()
    {
        Assert.Equal(TimeSpan.Zero, UpdateFeed.ReuseFor(found: false, limited: false));
        Assert.Equal(TimeSpan.FromMinutes(5), UpdateFeed.ReuseFor(found: true, limited: false));
        Assert.Equal(TimeSpan.FromHours(1), UpdateFeed.ReuseFor(found: false, limited: true));
    }
}
