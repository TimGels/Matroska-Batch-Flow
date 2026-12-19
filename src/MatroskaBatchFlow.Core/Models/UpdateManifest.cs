using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace MatroskaBatchFlow.Core.Models;

/// <summary>
/// Describes a risk in a range of application versions, independently of release availability.
/// </summary>
/// <param name="Id">Stable identifier retained across corrections.</param>
/// <param name="AffectedFrom">First affected version, inclusive.</param>
/// <param name="Title">Short description of the risk.</param>
/// <param name="Message">Plain-text explanation.</param>
/// <param name="AffectedBefore">Exclusive upper bound, if different from the first fix.</param>
/// <param name="FixedVersion">First version fixing this particular issue, if known.</param>
/// <param name="Precautions">Optional steps to avoid the risk.</param>
/// <param name="DetailsUrl">Optional website article, subject to validation before opening.</param>
public sealed record CriticalAdvisory(
    string Id, Version AffectedFrom, string Title, string Message,
    Version? AffectedBefore = null, Version? FixedVersion = null, string? Precautions = null, string? DetailsUrl = null)
{
    /// <summary>
    /// Gets alternative sets of target restrictions. Omit to warn every build in the version range.
    /// </summary>
    [DisallowNull]
    public AdvisoryTarget[]? AffectedTargets { get; init; }

    /// <summary>
    /// Determines whether this installation is known to be affected.
    /// </summary>
    /// <param name="target">The installed release and package type.</param>
    /// <returns>Whether the advisory applies.</returns>
    public bool Affects(ReleaseTarget target) => Matches(target, includeUncertainInstallation: false);

    internal bool Matches(ReleaseTarget target, bool includeUncertainInstallation)
    {
        if (target.Version < AffectedFrom)
            return false;

        var exclusiveEnd = AffectedBefore ?? FixedVersion;
        if (exclusiveEnd is not null && target.Version >= exclusiveEnd)
            return false;

        return AffectedTargets is null
            || AffectedTargets.Any(rule => rule.Matches(target, includeUncertainInstallation));
    }
}

/// <summary>
/// Approved release candidates and active advisories published by the project website.
/// </summary>
/// <param name="SchemaVersion">The manifest format, not the application version.</param>
/// <param name="Releases">Approved releases for each platform, architecture, framework and distribution.</param>
/// <param name="Advisories">All active critical advisories, including those affecting other versions.</param>
public sealed record UpdateManifest(int SchemaVersion, ReleaseTarget[] Releases, CriticalAdvisory[] Advisories)
{
    private const string InvalidAdvisoryMessage = "Invalid critical advisory.";
    private const int MaxVersionComponent = 99_999;

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { DisallowNullSelectors } },
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    /// <summary>
    /// Reads a saved snapshot, including combined manifests cached before the feeds were separated.
    /// </summary>
    /// <param name="json">The v1 manifest.</param>
    /// <returns>The validated manifest.</returns>
    /// <exception cref="JsonException">The manifest is incomplete, invalid or unsupported.</exception>
    public static UpdateManifest Parse(string json) => ParseCached(json, null);

    /// <summary>
    /// Validates a cached advisory snapshot, optionally retaining warnings if the candidate list is invalid.
    /// </summary>
    /// <param name="json">The cached response.</param>
    /// <param name="reportInvalidReleases">Reports omitted candidates, or <see langword="null"/> for strict validation.</param>
    /// <returns>The validated snapshot.</returns>
    /// <exception cref="JsonException">The saved snapshot cannot be used.</exception>
    public static UpdateManifest ParseCached(string json, Action<JsonException>? reportInvalidReleases)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("releases", out _))
        {
            var legacy = root.Deserialize<UpdateManifest>(Options)
                ?? throw new JsonException("Missing cached manifest.");
            ValidateAdvisories(legacy.SchemaVersion, legacy.Advisories);
            ValidateReleases(legacy.Releases);
            return legacy;
        }

        return ValidateFeed(root.Deserialize<AdvisoryFeed>(Options), reportInvalidReleases);
    }

    /// <summary>
    /// Reads the dedicated advisory feed. A broken candidate list cannot suppress valid warnings.
    /// </summary>
    /// <param name="json">The v1 advisory response.</param>
    /// <param name="reportInvalidReleases">Reports why no update can be recommended.</param>
    /// <returns>The validated warnings and any usable release candidates.</returns>
    /// <exception cref="JsonException">The warning snapshot is incomplete, invalid or unsupported.</exception>
    public static UpdateManifest ParseAdvisoryFeed(string json, Action<JsonException> reportInvalidReleases) =>
        ValidateFeed(JsonSerializer.Deserialize<AdvisoryFeed>(json, Options), reportInvalidReleases);

    private static UpdateManifest ValidateFeed(AdvisoryFeed? feed, Action<JsonException>? reportInvalidReleases)
    {
        if (feed is null || !IsText(feed.Revision, 128))
            throw new JsonException("Invalid advisory revision.");

        ValidateAdvisories(feed.SchemaVersion, feed.Advisories);
        ReleaseTarget[] releases;
        try
        {
            if (feed.AvailableReleases.ValueKind == JsonValueKind.Undefined)
                throw new JsonException("Missing available releases.");

            releases = feed.AvailableReleases.Deserialize<ReleaseTarget[]>(Options)
                ?? throw new JsonException("Invalid release list.");
            ValidateReleases(releases);
        }
        // Never treat a partial response as confirmation that all warnings were withdrawn.
        catch (JsonException ex) when (feed.Advisories.Length > 0 && reportInvalidReleases is not null)
        {
            reportInvalidReleases(ex);
            releases = [];
        }

        return new UpdateManifest(feed.SchemaVersion, releases, feed.Advisories);
    }

    private static void ValidateReleases(ReleaseTarget[] releases)
    {
        if (!releases.All(IsValidRelease))
            throw new JsonException("Invalid release list.");
    }

    private static void ValidateAdvisories(int schemaVersion, CriticalAdvisory[] advisories)
    {
        if (schemaVersion != 1)
            throw new JsonException("Unsupported manifest.");

        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var advisory in advisories)
        {
            if (advisory is null || !IsText(advisory.Id, 80))
                throw new JsonException(InvalidAdvisoryMessage);

            if (!seenIds.Add(advisory.Id))
                throw new JsonException(InvalidAdvisoryMessage);

            ValidateTargets(advisory.AffectedTargets);
            ValidateText(advisory);
            ValidateVersionRange(advisory);
        }
    }

    private sealed record AdvisoryFeed(
        int SchemaVersion, string Revision, CriticalAdvisory[] Advisories, JsonElement AvailableReleases = default);

    /// <summary>
    /// Finds the newest eligible release not affected by any active advisory.
    /// </summary>
    /// <param name="installed">Current build including its installation method, if known.</param>
    /// <returns>The recommended version, or <see langword="null"/> if none qualifies.</returns>
    public Version? Recommend(ReleaseTarget installed)
    {
        Version? newest = null;
        foreach (var release in Releases)
        {
            if (!release.CanUpdate(installed) || (newest is not null && release.Version <= newest))
                continue;

            // Shared installer/ZIP entries must be checked as the package the user would update.
            // An unknown package cannot justify a warning, but it cannot rule out a risk either.
            var candidate = installed with { Version = release.Version };
            if (!Advisories.Any(item => item.Matches(candidate, includeUncertainInstallation: true)))
            {
                newest = release.Version;
            }
        }

        return newest;
    }

    private static bool IsValidRelease(ReleaseTarget? release)
    {
        if (release is null || !IsReleaseVersion(release.Version))
            return false;

        if (!IsIdentifier(release.Platform) || !IsIdentifier(release.Architecture))
            return false;

        if (!IsIdentifier(release.Framework) || !IsIdentifier(release.Distribution))
            return false;

        if (release.Channel is not (null or "stable" or "preview"))
            return false;

        return release.Installation is null || IsIdentifier(release.Installation);
    }

    private static void DisallowNullSelectors(JsonTypeInfo type)
    {
        if (type.Type != typeof(AdvisoryTarget))
            return;

        // Missing fields are wildcards. A supplied field must have a value.
        foreach (var selector in type.Properties)
        {
            selector.IsSetNullable = false;
        }
    }

    private static void ValidateTargets(AdvisoryTarget[]? targets)
    {
        if (targets is null)
            return;

        if (targets.Length == 0 || !targets.All(IsValidTarget))
            throw new JsonException(InvalidAdvisoryMessage);
    }

    private static bool IsValidTarget(AdvisoryTarget? target)
    {
        if (target is null)
            return false;

        string?[] fields = [target.Platform, target.Architecture, target.Framework, target.Distribution, target.Installation];
        return fields.Any(field => field is not null) && fields.All(field => field is null || IsIdentifier(field));
    }

    private static void ValidateText(CriticalAdvisory advisory)
    {
        if (!IsText(advisory.Title, 160) || !IsText(advisory.Message, 2000))
            throw new JsonException(InvalidAdvisoryMessage);

        if (advisory.Precautions is { } precautions && !IsText(precautions, 2000))
            throw new JsonException(InvalidAdvisoryMessage);
    }

    private static void ValidateVersionRange(CriticalAdvisory advisory)
    {
        var start = advisory.AffectedFrom;
        var end = advisory.AffectedBefore;
        var fix = advisory.FixedVersion;

        if (!IsReleaseVersion(start))
            throw new JsonException(InvalidAdvisoryMessage);

        if (end is not null && !IsLaterRelease(end, start))
            throw new JsonException(InvalidAdvisoryMessage);

        if (fix is null)
            return;

        if (!IsLaterRelease(fix, start))
            throw new JsonException(InvalidAdvisoryMessage);

        if (end is not null && fix < end)
            throw new JsonException(InvalidAdvisoryMessage);
    }

    private static bool IsLaterRelease(Version version, Version start) =>
        IsReleaseVersion(version) && version > start;

    // System.Version uses -1 for omitted components. The manifest requires exactly three.
    private static bool IsReleaseVersion(Version? version) =>
        version is
        {
            Major: <= MaxVersionComponent,
            Minor: <= MaxVersionComponent,
            Build: >= 0 and <= MaxVersionComponent,
            Revision: -1
        };

    private static bool IsIdentifier(string value) =>
        value.Length is > 0 and <= 32 && value.All(char.IsAsciiLetterOrDigit);

    private static bool IsText(string value, int limit) => !string.IsNullOrWhiteSpace(value) && value.Length <= limit;
}
