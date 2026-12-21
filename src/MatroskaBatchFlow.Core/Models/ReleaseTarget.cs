using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;
using NuGet.Versioning;

namespace MatroskaBatchFlow.Core.Models;

/// <summary>
/// Identifies an installed build or one available or historical release target.
/// </summary>
/// <param name="Version">Semantic version.</param>
/// <param name="Platform">Operating system, for example windows or linux.</param>
/// <param name="Architecture">Architecture of the application binary, not the host.</param>
/// <param name="Framework">Application framework, for example winappsdk or skia.</param>
/// <param name="Distribution">Distribution method, independent of the download host.</param>
/// <param name="Installation">Package type, or null for an unlabelled installation or a legacy shared release.</param>
public sealed record ReleaseTarget(
    NuGetVersion Version, string Platform, string Architecture, string Framework, string Distribution,
    string? Installation = null)
{
    /// <summary>
    /// Gets the published channel, if this target represents a release.
    /// </summary>
    [DisallowNull]
    public string? Channel { get; init; }

    /// <summary>
    /// Gets when this target was published, if supplied.
    /// </summary>
    public DateTimeOffset? PublishedAt { get; init; }

    /// <summary>
    /// Gets whether this release target is still available for installation.
    /// </summary>
    [JsonIgnore]
    public bool IsAvailable { get; init; } = true;

    /// <summary>
    /// Gets whether the Microsoft Store manages this release.
    /// </summary>
    [JsonIgnore]
    public bool IsStore => Distribution == "microsoftStore";

    internal bool CanUpdate(ReleaseTarget installed) =>
        IsAvailable
        && SemVerComparer.Compare(Version, installed.Version) > 0
        && Platform == installed.Platform
        && Architecture == installed.Architecture
        && Framework == installed.Framework
        && Distribution == installed.Distribution
        && SupportsInstallation(installed);

    private bool SupportsInstallation(ReleaseTarget installed)
    {
        if (Installation is null)
        {
            return installed is not { Distribution: "direct", Installation: "msix" };
        }

        if (installed.Installation is not null)
        {
            return Installation == installed.Installation;
        }

        return installed.Distribution switch
        {
            "microsoftStore" => Installation == "msix",
            "direct" => installed.Platform switch
            {
                "windows" => Installation is "installer" or "standalone",
                "linux" => Installation is "appImage" or "deb",
                "macos" => Installation == "dmg",
                _ => false
            },
            _ => false
        };
    }
}

/// <summary>
/// One advisory condition. Every specified field must match the same installation.
/// </summary>
/// <param name="Platform">Optional operating system.</param>
/// <param name="Architecture">Optional application architecture.</param>
/// <param name="Framework">Optional application framework.</param>
/// <param name="Distribution">Optional distribution method.</param>
/// <param name="Installation">Optional installation method.</param>
public sealed record AdvisoryTarget(
    string? Platform = null, string? Architecture = null, string? Framework = null,
    string? Distribution = null, string? Installation = null)
{
    internal bool Matches(ReleaseTarget target, bool includeUncertainInstallation) =>
        (Platform is null || Platform == target.Platform)
        && (Architecture is null || Architecture == target.Architecture)
        && (Framework is null || Framework == target.Framework)
        && (Distribution is null || Distribution == target.Distribution)
        && MatchesInstallation(target, includeUncertainInstallation);

    private bool MatchesInstallation(ReleaseTarget target, bool includeUncertainInstallation)
    {
        if (Installation is null || Installation == target.Installation)
            return true;

        if (!includeUncertainInstallation || target.Installation is not null)
            return false;

        if (target.IsStore)
            return Installation == "msix";

        return Installation switch
        {
            "appImage" or "deb" => target.Platform == "linux",
            "dmg" => target.Platform == "macos",
            "msix" => target.Platform == "windows",
            _ => true
        };
    }
}
