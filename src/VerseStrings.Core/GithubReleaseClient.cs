using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace VerseStrings.Core;

public sealed class GithubReleaseClient
{
    public const string UserAgent = "VerseStrings";

    private readonly HttpClient _http;

    public GithubReleaseClient(HttpClient http)
    {
        _http = http;
    }

    /// <summary>
    /// Resolves the latest release of <paramref name="repo"/> to the asset
    /// matching <paramref name="assetPattern"/>. Returns <c>null</c> when the
    /// request fails or the release has no assets yet (both transient — the
    /// caller should stay quiet and retry next interval). Throws
    /// <see cref="ReleaseLookupException"/> when assets exist but none is
    /// usable — that's a layout change upstream and must be surfaced, not
    /// mistaken for "already up to date".
    /// </summary>
    public async Task<ReleaseInfo?> GetLatestAsync(string repo, string assetPattern, CancellationToken ct = default)
    {
        var payload = await FetchLatestPayloadAsync(repo, ct);
        if (payload is null || string.IsNullOrWhiteSpace(payload.TagName)) return null;

        var assetNames = payload.Assets
            .Select(a => a.Name)
            .Where(n => !string.IsNullOrEmpty(n))
            .Cast<string>()
            .ToList();
        if (assetNames.Count == 0) return null;

        var matchedName = AssetMatcher.SelectFirst(assetNames, assetPattern);
        if (matchedName is null)
        {
            throw new ReleaseLookupException(
                $"{repo} release \"{payload.TagName}\" has no asset matching \"{assetPattern}\". " +
                $"Assets present: {string.Join(", ", assetNames)}. " +
                "The pack author may have renamed their download — check for a VerseStrings update.");
        }

        var asset = payload.Assets.First(a =>
            string.Equals(a.Name, matchedName, StringComparison.Ordinal));
        if (string.IsNullOrWhiteSpace(asset.BrowserDownloadUrl))
        {
            throw new ReleaseLookupException(
                $"{repo} release \"{payload.TagName}\" asset \"{matchedName}\" has no download URL.");
        }

        var sha256 = ExtractSha256(asset.Digest);
        if (sha256 is null)
        {
            throw new ReleaseLookupException(
                $"{repo} release \"{payload.TagName}\" asset \"{matchedName}\" has no SHA-256 digest, " +
                "so its download can't be verified.");
        }

        return new ReleaseInfo(
            TagName: payload.TagName,
            Name: payload.Name ?? payload.TagName,
            AssetName: asset.Name!,
            AssetDownloadUrl: asset.BrowserDownloadUrl,
            AssetSha256: sha256);
    }

    /// <summary>
    /// Returns the latest release's tag name, or <c>null</c> if the request
    /// fails or the response is missing a tag. Used by the self-update check,
    /// which doesn't care about asset metadata.
    /// </summary>
    public async Task<string?> GetLatestTagAsync(string repo, CancellationToken ct = default)
    {
        var payload = await FetchLatestPayloadAsync(repo, ct);
        return string.IsNullOrWhiteSpace(payload?.TagName) ? null : payload.TagName;
    }

    private async Task<ReleasePayload?> FetchLatestPayloadAsync(string repo, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{repo}/releases/latest");
        req.Headers.UserAgent.ParseAdd(UserAgent);
        req.Headers.Accept.ParseAdd("application/vnd.github+json");

        using var resp = await _http.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode) return null;

        return await resp.Content.ReadFromJsonAsync<ReleasePayload>(cancellationToken: ct);
    }

    public async Task DownloadAssetAsync(ReleaseInfo release, string destinationPath, CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, release.AssetDownloadUrl);
        req.Headers.UserAgent.ParseAdd(UserAgent);

        using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        resp.EnsureSuccessStatusCode();

        await using var fs = File.Create(destinationPath);
        await resp.Content.CopyToAsync(fs, ct);
    }

    private static string? ExtractSha256(string? digest)
    {
        if (string.IsNullOrWhiteSpace(digest)) return null;
        const string prefix = "sha256:";
        return digest.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            ? digest[prefix.Length..]
            : digest;
    }

    private sealed class ReleasePayload
    {
        [JsonPropertyName("tag_name")] public string? TagName { get; set; }
        [JsonPropertyName("name")] public string? Name { get; set; }
        [JsonPropertyName("assets")] public List<AssetPayload> Assets { get; set; } = new();
    }

    private sealed class AssetPayload
    {
        [JsonPropertyName("name")] public string? Name { get; set; }
        [JsonPropertyName("browser_download_url")] public string? BrowserDownloadUrl { get; set; }
        [JsonPropertyName("digest")] public string? Digest { get; set; }
    }
}
