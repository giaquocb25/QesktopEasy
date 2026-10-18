using SimpleFences.Core.Updates;

namespace SimpleFences.Tests.Core;

public sealed class UpdateCheckTests
{
    private const string Repo = "gq/QesktopEasy";

    private static string ReleaseJson(string tag, bool draft = false, bool prerelease = false) => $$"""
        {
          "tag_name": "{{tag}}",
          "html_url": "https://github.com/{{Repo}}/releases/tag/{{tag}}",
          "draft": {{(draft ? "true" : "false")}},
          "prerelease": {{(prerelease ? "true" : "false")}},
          "body": "- Thêm kiểm tra cập nhật\r\n- Sửa lỗi",
          "assets": [
            { "name": "QesktopEasy-1.0.0-win-x64.zip", "size": 82000000, "browser_download_url": "https://github.com/{{Repo}}/releases/download/{{tag}}/QesktopEasy-1.0.0-win-x64.zip" },
            { "name": "QesktopEasy-1.0.0-win-x64-framework-dependent.zip", "size": 7200000, "browser_download_url": "https://github.com/{{Repo}}/releases/download/{{tag}}/QesktopEasy-1.0.0-win-x64-framework-dependent.zip" },
            { "name": "SHA256SUMS.txt", "size": 300, "browser_download_url": "https://github.com/{{Repo}}/releases/download/{{tag}}/SHA256SUMS.txt" }
          ]
        }
        """;

    [Theory]
    [InlineData("v1.2.3", "1.2.3")]
    [InlineData("1.2.3", "1.2.3")]
    [InlineData("V2.0", "2.0.0")]
    [InlineData(" v0.9.1 ", "0.9.1")]
    public void Versions_AreReadFromTags(string tag, string expected) =>
        Assert.Equal(expected, UpdateCheck.Format(UpdateCheck.ParseVersion(tag)!));

    [Theory]
    [InlineData("")]
    [InlineData("latest")]
    [InlineData("v1.0.0-beta")]
    [InlineData(null)]
    public void UnusableTags_AreIgnored(string? tag) => Assert.Null(UpdateCheck.ParseVersion(tag));

    [Fact]
    public void Check_IsDueEveryTwoWeeks()
    {
        var now = new DateTimeOffset(2026, 10, 18, 12, 0, 0, TimeSpan.FromHours(7));

        Assert.True(UpdateCheck.IsDue(null, now));
        Assert.False(UpdateCheck.IsDue(now.AddDays(-13.9), now));
        Assert.True(UpdateCheck.IsDue(now.AddDays(-14), now));
        Assert.True(UpdateCheck.IsDue(now.AddDays(3), now)); // clock went backwards
        Assert.Equal(TimeSpan.FromDays(14), UpdateCheck.Interval);
    }

    [Fact]
    public void Release_IsParsed_WithAssetsAndNotes()
    {
        var release = UpdateCheck.ParseRelease(ReleaseJson("v1.0.0"))!;

        Assert.Equal(new Version(1, 0, 0), release.Version);
        Assert.Equal("- Thêm kiểm tra cập nhật\n- Sửa lỗi", release.Notes);
        Assert.Equal(3, release.Assets.Count);
        Assert.EndsWith("-win-x64.zip", UpdateCheck.PickPackage(release, frameworkDependent: false)!.Name);
        Assert.EndsWith("-framework-dependent.zip", UpdateCheck.PickPackage(release, frameworkDependent: true)!.Name);
    }

    [Fact]
    public void DraftsPrereleasesAndGarbage_AreNotOffered()
    {
        Assert.Null(UpdateCheck.ParseRelease(ReleaseJson("v1.0.0", draft: true)));
        Assert.Null(UpdateCheck.ParseRelease(ReleaseJson("v1.0.0", prerelease: true)));
        Assert.Null(UpdateCheck.ParseRelease("<html>rate limited</html>"));
        Assert.Null(UpdateCheck.ParseRelease("[]"));
    }

    [Fact]
    public void OnlyNewerAndNotSkippedVersions_AreOffered()
    {
        var release = UpdateCheck.ParseRelease(ReleaseJson("v1.0.0"))!;

        Assert.True(UpdateCheck.ShouldOffer(release, new Version(0, 9, 0), null));
        Assert.False(UpdateCheck.ShouldOffer(release, new Version(1, 0, 0), null));
        Assert.False(UpdateCheck.ShouldOffer(release, new Version(1, 0, 0, 0), null)); // assembly versions have 4 parts
        Assert.False(UpdateCheck.ShouldOffer(release, new Version(1, 1, 0), null));
        Assert.False(UpdateCheck.ShouldOffer(release, new Version(0, 9, 0), "1.0.0"));
        Assert.True(UpdateCheck.ShouldOffer(release, new Version(0, 9, 0), "0.9.5")); // a later version is offered again
    }

    [Theory]
    [InlineData("https://github.com/gq/QesktopEasy/releases/download/v1.0.0/x.zip", true)]
    [InlineData("http://github.com/gq/QesktopEasy/releases/download/v1.0.0/x.zip", false)]
    [InlineData("https://github.com/other/QesktopEasy/releases/download/v1.0.0/x.zip", false)]
    [InlineData("https://evil.example/gq/QesktopEasy/releases/download/v1.0.0/x.zip", false)]
    [InlineData("https://github.com.evil.example/gq/QesktopEasy/releases/download/v1.0.0/x.zip", false)]
    [InlineData("https://github.com/gq/QesktopEasy/archive/main.zip", false)]
    public void Downloads_ComeOnlyFromThisRepositorysReleases(string url, bool trusted) =>
        Assert.Equal(trusted, UpdateCheck.IsTrustedDownload(url, Repo));

    [Fact]
    public void Checksums_AreMatchedByFileName()
    {
        string hash = new('a', 64), other = new('b', 64);
        string sums = $"{other}  QesktopEasy-1.0.0-win-x64-framework-dependent.zip\r\n{hash.ToUpperInvariant()}  QesktopEasy-1.0.0-win-x64.zip\r\nnot a line\n";

        Assert.Equal(hash, UpdateCheck.ExpectedHash(sums, "QesktopEasy-1.0.0-win-x64.zip"));
        Assert.Equal(other, UpdateCheck.ExpectedHash(sums, "QesktopEasy-1.0.0-win-x64-framework-dependent.zip"));
        Assert.Null(UpdateCheck.ExpectedHash(sums, "missing.zip"));
    }

    [Theory]
    [InlineData("gq/QesktopEasy", true)]
    [InlineData("some-user/qesktop.easy_1", true)]
    [InlineData("", false)]
    [InlineData("QesktopEasy", false)]
    [InlineData("a/b/c", false)]
    [InlineData("../x", false)]
    [InlineData("gq/Qesktop Easy", false)]
    public void Repository_MustBeOwnerSlashName(string repository, bool valid) =>
        Assert.Equal(valid, UpdateCheck.IsValidRepository(repository));
}
