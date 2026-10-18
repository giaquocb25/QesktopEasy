using System.Text.Json;

namespace SimpleFences.Core.Updates;

/// <summary>A file attached to a GitHub release.</summary>
public sealed record ReleaseAsset(string Name, long Size, string DownloadUrl);

/// <summary>The latest published release (drafts and pre-releases are never returned by GitHub's "latest").</summary>
public sealed record ReleaseInfo(Version Version, string Tag, string PageUrl, string Notes, IReadOnlyList<ReleaseAsset> Assets);

/// <summary>
/// Rules of the update check (pure, testable): every 14 days, against the "latest release" of a GitHub repository.
/// Only release files from github.com are ever downloaded, and an installer is only started after its SHA-256 matches
/// the SHA256SUMS.txt published with the same release.
/// </summary>
public static class UpdateCheck
{
    public static readonly TimeSpan Interval = TimeSpan.FromDays(14);

    /// <summary>After a failed check (offline, GitHub unavailable) the next try is a day later, not 14 days.</summary>
    public static readonly TimeSpan RetryAfterFailure = TimeSpan.FromDays(1);

    public const string ChecksumsAssetName = "SHA256SUMS.txt";

    public const int MaxNotesLength = 4000;

    /// <summary>"owner/repo" with GitHub's allowed characters only.</summary>
    public static bool IsValidRepository(string? repository)
    {
        if (string.IsNullOrWhiteSpace(repository))
        {
            return false;
        }

        var parts = repository.Split('/');
        return parts.Length == 2 && parts.All(p => p.Length is > 0 and <= 100 && p.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.') && p != "." && p != "..");
    }

    public static string LatestReleaseApiUrl(string repository) => $"https://api.github.com/repos/{repository}/releases/latest";

    /// <summary>Due 14 days after the last check (also when the clock went backwards).</summary>
    public static bool IsDue(DateTimeOffset? lastCheck, DateTimeOffset now) => lastCheck is not { } last || now - last >= Interval || last > now;

    /// <summary>"v1.2.3", "1.2.3", "1.2" → Version with 3 parts; anything else (pre-release suffixes included) → null.</summary>
    public static Version? ParseVersion(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag))
        {
            return null;
        }

        string text = tag.Trim();
        if (text.StartsWith('v') || text.StartsWith('V'))
        {
            text = text[1..];
        }

        if (!Version.TryParse(text, out var version))
        {
            return null;
        }

        return Normalize(version);
    }

    public static string Format(Version version) => Normalize(version).ToString(3);

    /// <summary>Offer <paramref name="release"/> when it is newer than the running version and not skipped by the user.</summary>
    public static bool ShouldOffer(ReleaseInfo release, Version current, string? skippedVersion) =>
        release.Version > Normalize(current)
        && !(ParseVersion(skippedVersion) is { } skipped && skipped == release.Version);

    /// <summary>Reads GitHub's "latest release" JSON; null when it is not a usable release.</summary>
    public static ReleaseInfo? ParseRelease(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || Bool(root, "draft") || Bool(root, "prerelease")
                || ParseVersion(Str(root, "tag_name")) is not { } version)
            {
                return null;
            }

            var assets = new List<ReleaseAsset>();
            if (root.TryGetProperty("assets", out var list) && list.ValueKind == JsonValueKind.Array)
            {
                foreach (var a in list.EnumerateArray())
                {
                    string name = Str(a, "name"), url = Str(a, "browser_download_url");
                    long size = a.TryGetProperty("size", out var s) && s.TryGetInt64(out long n) ? n : 0;
                    if (name.Length > 0 && url.Length > 0)
                    {
                        assets.Add(new ReleaseAsset(name, size, url));
                    }
                }
            }

            string notes = Str(root, "body").Replace("\r\n", "\n").Trim();
            if (notes.Length > MaxNotesLength)
            {
                notes = notes[..MaxNotesLength] + "…";
            }

            return new ReleaseInfo(version, Str(root, "tag_name"), Str(root, "html_url"), notes, assets);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The zip matching the running build: self-contained "…-win-x64.zip" or "…-win-x64-framework-dependent.zip".</summary>
    public static ReleaseAsset? PickPackage(ReleaseInfo release, bool frameworkDependent)
    {
        string suffix = frameworkDependent ? "-win-x64-framework-dependent.zip" : "-win-x64.zip";
        return release.Assets.FirstOrDefault(a =>
            a.Name.StartsWith("QesktopEasy-", StringComparison.OrdinalIgnoreCase)
            && a.Name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Downloads are allowed only from this repository's release files on github.com (over HTTPS).</summary>
    public static bool IsTrustedDownload(string url, string repository) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps
        && uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase)
        && uri.AbsolutePath.StartsWith($"/{repository}/releases/download/", StringComparison.OrdinalIgnoreCase);

    /// <summary>The release page may be opened in the browser only when it belongs to the repository.</summary>
    public static bool IsTrustedPage(string url, string repository) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps
        && uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase)
        && uri.AbsolutePath.StartsWith($"/{repository}/releases", StringComparison.OrdinalIgnoreCase);

    /// <summary>SHA256SUMS.txt ("&lt;hex&gt;  &lt;file name&gt;" per line) → hash of <paramref name="fileName"/>, lower-case; null when absent.</summary>
    public static string? ExpectedHash(string checksums, string fileName)
    {
        foreach (string raw in checksums.Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length < 66 || line[64] != ' ')
            {
                continue;
            }

            string hash = line[..64], name = line[64..].Trim().TrimStart('*');
            if (hash.All(char.IsAsciiHexDigit) && string.Equals(name, fileName, StringComparison.OrdinalIgnoreCase))
            {
                return hash.ToLowerInvariant();
            }
        }

        return null;
    }

    private static Version Normalize(Version v) => new(v.Major, Math.Max(0, v.Minor), Math.Max(0, v.Build));

    private static string Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? string.Empty : string.Empty;

    private static bool Bool(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
}
