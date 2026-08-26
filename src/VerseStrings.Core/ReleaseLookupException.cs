namespace VerseStrings.Core;

/// <summary>
/// The upstream release exists but can't be installed from: no asset matched
/// the pack's <see cref="Pack.AssetPattern"/>, or the matched asset is missing
/// its download URL or SHA-256 digest. Distinct from a transient network
/// failure (which <see cref="GithubReleaseClient.GetLatestAsync"/> reports as
/// <c>null</c>) because this one won't fix itself — it means the pack author
/// changed their release layout and VerseStrings needs a new pattern.
/// </summary>
public sealed class ReleaseLookupException : Exception
{
    public ReleaseLookupException(string message) : base(message) { }
}
