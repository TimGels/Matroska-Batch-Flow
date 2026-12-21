using NuGet.Versioning;

namespace MatroskaBatchFlow.Uno.Models;

/// <summary>
/// A warning applicable to the running version with only trusted, distribution-specific actions.
/// </summary>
/// <param name="Advisory">The risk and precautions to show, including offline.</param>
/// <param name="DetailsUri">Approved advisory page, if available. Version details are always available locally.</param>
/// <param name="RecommendedVersion">A newer, unaffected release, if available.</param>
/// <param name="UpdateUri">The Store listing or the recommended version's page on the project website.</param>
public sealed record AdvisoryWarning(CriticalAdvisory Advisory, Uri? DetailsUri, NuGetVersion? RecommendedVersion, Uri? UpdateUri)
{
    /// <summary>
    /// Gets the localized recommendation for the current installation.
    /// </summary>
    public string Recommendation => RecommendedVersion is null
        ? UiText.Get("AdvisoryNoUpdate")
        : UiText.Format("AdvisoryRecommendation", RecommendedVersion);

    /// <summary>
    /// Gets whether to offer the update action alongside the advisory.
    /// </summary>
    public bool HasUpdate => UpdateUri is not null;
}

/// <summary>
/// Advisory-only feed and retry state. Never persist a recommendation across application upgrades.
/// </summary>
public sealed class UpdateCache
{
    /// <summary>
    /// Gets or sets the last successfully validated response.
    /// </summary>
    public string? ManifestJson { get; set; }

    /// <summary>
    /// Gets or sets when the last attempt finished.
    /// </summary>
    public DateTimeOffset? LastAttemptUtc { get; set; }

    /// <summary>
    /// Gets or sets whether to retry sooner and withhold unconfirmed update links.
    /// </summary>
    public bool LastCheckFailed { get; set; }
}
