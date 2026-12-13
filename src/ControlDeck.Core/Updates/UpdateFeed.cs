using System.Text.Json;
using System.Text.RegularExpressions;

namespace ControlDeck.Core.Updates;

public sealed record UpdateInfo(string Version, string DownloadUrl, string Sha256, long SizeBytes, string? Notes);

/// <summary>
/// Reads the project's latest GitHub release. An update is only usable when
/// the release carries a setup file from this repository together with the
/// SHA-256 GitHub recorded for it; the download is checked against that.
/// </summary>
public static partial class UpdateFeed
{
    public const string Repository = "HexaPixora/msi-control-deck";

    /// <summary>Upper bound for a setup file; today's is about 3 MB.</summary>
    public const long MaxSizeBytes = 200L * 1024 * 1024;

    public static string LatestReleaseUrl => $"https://api.github.com/repos/{Repository}/releases/latest";

    /// <summary>
    /// The address that leads to the newest release's page. Unlike
    /// <see cref="LatestReleaseUrl"/> it is not one of the 60 questions an hour
    /// that GitHub allows everyone behind the same internet address together.
    /// </summary>
    public static string LatestPageUrl => $"https://github.com/{Repository}/releases/latest";

    private static string DownloadPrefix => $"https://github.com/{Repository}/releases/download/";

    /// <summary>The version in the address <see cref="LatestPageUrl"/> leads to, or null when it is not one of this project's releases.</summary>
    public static string? VersionAt(string? address)
    {
        var releases = $"https://github.com/{Repository}/releases/tag/";
        return address is not null && address.StartsWith(releases, StringComparison.OrdinalIgnoreCase)
            && VersionPattern().Match(address[releases.Length..]) is { Success: true } version ? version.Value : null;
    }

    /// <summary>Where a version's setup file is, for seeing whether it is there already.</summary>
    public static string SetupUrl(string version) => $"{DownloadPrefix}v{version}/ControlDeckSetup-{version}.exe";

    /// <summary>Null when the release has no setup file this app would accept.</summary>
    public static UpdateInfo? Parse(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var release = document.RootElement;
            if (release.ValueKind != JsonValueKind.Object
                || IsTrue(release, "draft")
                || IsTrue(release, "prerelease")
                || Text(release, "tag_name") is not { } tag
                || VersionPattern().Match(tag) is not { Success: true } version
                || !release.TryGetProperty("assets", out var assets)
                || assets.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            foreach (var asset in assets.EnumerateArray())
            {
                if (Text(asset, "name") is not { } name
                    || !SetupNamePattern().IsMatch(name)
                    || Text(asset, "browser_download_url") is not { } url
                    || !url.StartsWith(DownloadPrefix, StringComparison.Ordinal)
                    || Text(asset, "digest") is not { } digest
                    || DigestPattern().Match(digest) is not { Success: true } hash
                    || !asset.TryGetProperty("size", out var size)
                    || !size.TryGetInt64(out var bytes)
                    || bytes is <= 0 or > MaxSizeBytes)
                {
                    continue;
                }

                return new UpdateInfo(version.Value, url, hash.Groups[1].Value.ToLowerInvariant(), bytes, Text(release, "body"));
            }

            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// How long an answer is used instead of asking again. GitHub allows few
    /// anonymous requests per hour for a whole network address, so a release is
    /// kept for a few minutes and a refusal for an hour. Any other problem is not
    /// kept: the next check asks again.
    /// </summary>
    public static TimeSpan ReuseFor(bool found, bool limited) =>
        limited ? TimeSpan.FromHours(1) : found ? TimeSpan.FromMinutes(5) : TimeSpan.Zero;

    public static bool IsNewer(string candidate, string current) =>
        Version.TryParse(candidate, out var a) && Version.TryParse(current, out var b) && a > b;

    private static bool IsTrue(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    [GeneratedRegex(@"\d+\.\d+\.\d+")]
    private static partial Regex VersionPattern();

    [GeneratedRegex(@"^ControlDeckSetup-\d+\.\d+\.\d+\.exe$")]
    private static partial Regex SetupNamePattern();

    [GeneratedRegex(@"^sha256:([0-9a-fA-F]{64})$")]
    private static partial Regex DigestPattern();
}
