using System.Net;
using System.Text;
using VerseStrings.Core;
using Xunit;

namespace VerseStrings.Core.Tests;

public class GithubReleaseClientTests
{
    private const string Repo = "MrKraken/StarStrings";
    private const string Pattern = @"^StarStrings(-LIVE)?\.zip$";

    // Mirrors the real Aug-2026 payload shape: rolling "latest" tag, one asset.
    private const string LivePayload = """
        {
          "tag_name": "latest",
          "name": "Latest Build",
          "assets": [
            {
              "name": "StarStrings-LIVE.zip",
              "browser_download_url": "https://github.com/MrKraken/StarStrings/releases/download/latest/StarStrings-LIVE.zip",
              "digest": "sha256:fa75406b5f625ab00fcf76a268a2923c5ab7e46e7903e240f9718ad9ba22e5d7"
            }
          ]
        }
        """;

    [Fact]
    public async Task GetLatestAsync_ReturnsReleaseInfo_WhenAssetMatches()
    {
        var client = Client(HttpStatusCode.OK, LivePayload);

        var release = await client.GetLatestAsync(Repo, Pattern);

        Assert.NotNull(release);
        Assert.Equal("latest", release!.TagName);
        Assert.Equal("StarStrings-LIVE.zip", release.AssetName);
        Assert.Equal("fa75406b5f625ab00fcf76a268a2923c5ab7e46e7903e240f9718ad9ba22e5d7", release.AssetSha256);
    }

    [Fact]
    public async Task GetLatestAsync_Throws_WhenReleaseExistsButNoAssetMatches()
    {
        // Why: this is the exact failure that silently stalled StarStrings
        // updates for six weeks in 2026 — the old pattern was "StarStrings.zip".
        var client = Client(HttpStatusCode.OK, LivePayload);

        var ex = await Assert.ThrowsAsync<ReleaseLookupException>(
            () => client.GetLatestAsync(Repo, "StarStrings.zip"));

        Assert.Contains(Repo, ex.Message);
        Assert.Contains("\"latest\"", ex.Message);
        Assert.Contains("StarStrings.zip", ex.Message);      // what we looked for
        Assert.Contains("StarStrings-LIVE.zip", ex.Message); // what was actually there
    }

    [Fact]
    public async Task GetLatestAsync_Throws_WhenMatchedAssetHasNoDigest()
    {
        var payload = LivePayload.Replace(
            "\"digest\": \"sha256:fa75406b5f625ab00fcf76a268a2923c5ab7e46e7903e240f9718ad9ba22e5d7\"",
            "\"digest\": null");
        var client = Client(HttpStatusCode.OK, payload);

        await Assert.ThrowsAsync<ReleaseLookupException>(
            () => client.GetLatestAsync(Repo, Pattern));
    }

    [Fact]
    public async Task GetLatestAsync_ReturnsNull_OnHttpFailure()
    {
        // Why null and not throw: offline / rate-limited is transient, and the
        // tray loop shouldn't toast every interval for it.
        var client = Client(HttpStatusCode.NotFound, "{\"message\":\"Not Found\"}");

        Assert.Null(await client.GetLatestAsync(Repo, Pattern));
    }

    [Fact]
    public async Task GetLatestAsync_ReturnsNull_WhenReleaseHasNoAssetsAtAll()
    {
        // A release with zero assets (e.g. the author tagged before uploading)
        // is "nothing to install yet", not a misconfiguration on our side.
        var client = Client(HttpStatusCode.OK, "{\"tag_name\":\"latest\",\"name\":\"x\",\"assets\":[]}");

        Assert.Null(await client.GetLatestAsync(Repo, Pattern));
    }

    private static GithubReleaseClient Client(HttpStatusCode status, string json) =>
        new(new HttpClient(new StubHandler(status, json)));

    private sealed class StubHandler(HttpStatusCode status, string json) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            });
    }
}
