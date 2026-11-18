using Ocs.Core;

namespace Ocs.Tests;

public class ReleaseFeedTests
{
    const string Json = """
        {
          "tag_name": "v0.2.0-beta", "html_url": "https://github.com/acme/ocs/releases/tag/v0.2.0-beta", "draft": false,
          "body": "Empty runs home, cargo damage.",
          "assets": [
            { "name": "OCS-0.2.0-beta-win-x64.zip", "size": 47000000,
              "browser_download_url": "https://github.com/acme/ocs/releases/download/v0.2.0-beta/OCS-0.2.0-beta-win-x64.zip" },
            { "name": "evil-win-x64.zip", "size": 1, "browser_download_url": "https://example.com/evil-win-x64.zip" }
          ]
        }
        """;

    [Fact]
    public void Picks_the_windows_zip_of_the_same_repository()
    {
        var r = ReleaseFeed.Parse(Json, "acme/ocs")!;
        Assert.Equal(new Version(0, 2, 0), r.Version);
        Assert.EndsWith("OCS-0.2.0-beta-win-x64.zip", r.ZipUrl);
        Assert.Equal(47000000, r.ZipSize);
        Assert.Null(ReleaseFeed.Parse(Json, "someone/else")!.ZipUrl);
    }

    [Theory]
    [InlineData("v0.1.0-beta", 0, 1, 0)]
    [InlineData("1.2", 1, 2, -1)]
    [InlineData("0.1.0+abc123", 0, 1, 0)]
    public void Versions(string tag, int major, int minor, int build)
    {
        var v = ReleaseFeed.ParseVersion(tag)!;
        Assert.Equal((major, minor, build), (v.Major, v.Minor, v.Build));
    }

    [Fact]
    public void Drafts_and_bad_tags_are_ignored()
    {
        Assert.Null(ReleaseFeed.Parse("""{ "tag_name": "v9.0.0", "draft": true }""", "acme/ocs"));
        Assert.Null(ReleaseFeed.Parse("""{ "tag_name": "latest" }""", "acme/ocs"));
    }
}
