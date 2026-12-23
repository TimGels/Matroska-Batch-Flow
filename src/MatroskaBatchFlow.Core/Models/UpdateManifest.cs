using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Text.RegularExpressions;
using NuGet.Versioning;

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
    string Id, NuGetVersion AffectedFrom, string Title, string Message,
    NuGetVersion? AffectedBefore = null, NuGetVersion? FixedVersion = null, string? Precautions = null, string? DetailsUrl = null)
{
    // Add a requirement here once this build evaluates the feed feature it names.
    private static readonly string[] SupportedRequirements = [];

    /// <summary>
    /// Gets alternative sets of target restrictions. Omit to warn every build in the version range.
    /// </summary>
    [DisallowNull]
    public AdvisoryTarget[]? AffectedTargets { get; init; }

    /// <summary>
    /// Gets the feed features needed to evaluate this advisory's conditions exactly.
    /// </summary>
    [DisallowNull]
    public string[]? Requires { get; init; }

    /// <summary>
    /// Gets whether this build cannot evaluate some of the advisory's conditions.
    /// </summary>
    [JsonIgnore]
    public bool HasUnsupportedRequirements =>
        Requires?.Any(requirement => !SupportedRequirements.Contains(requirement, StringComparer.Ordinal)) == true;

    /// <summary>
    /// Determines whether this installation is known to be affected.
    /// </summary>
    /// <param name="target">The installed release and package type.</param>
    /// <returns>Whether the advisory applies.</returns>
    public bool Affects(ReleaseTarget target) => Matches(target, includeUncertainInstallation: false);

    internal bool Matches(ReleaseTarget target, bool includeUncertainInstallation)
    {
        if (SemVerComparer.Compare(target.Version, AffectedFrom) < 0)
        {
            return false;
        }

        var exclusiveEnd = AffectedBefore ?? FixedVersion;
        if (exclusiveEnd is not null && SemVerComparer.Compare(target.Version, exclusiveEnd) >= 0)
        {
            return false;
        }

        // Conditions this build cannot evaluate must broaden the warning, never hide it.
        if (HasUnsupportedRequirements)
        {
            return true;
        }

        return AffectedTargets is null
            || AffectedTargets.Any(rule => rule.Matches(target, includeUncertainInstallation));
    }
}

/// <summary>
/// Approved releases and active advisories published by the project website.
/// </summary>
/// <param name="SchemaVersion">The manifest format, not the application version.</param>
/// <param name="Releases">Available release candidates and history-only targets for the installed application.</param>
/// <param name="Advisories">All active critical advisories, including those affecting other versions.</param>
public sealed record UpdateManifest(int SchemaVersion, ReleaseTarget[] Releases, CriticalAdvisory[] Advisories)
{
    private const string InvalidAdvisoryMessage = "Invalid critical advisory.";
    private const string InvalidReleaseListMessage = "Release list must be a JSON array.";

    // NuGetVersion also accepts whitespace and four-part versions. Enforce the
    // SemVer 2.0.0 grammar first, using \z because $ allows a final newline.
    private static readonly Regex SemanticVersionPattern = new(
        @"^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)(?:-((?:0|[1-9][0-9]*|[0-9]*[A-Za-z-][0-9A-Za-z-]*)(?:\.(?:0|[1-9][0-9]*|[0-9]*[A-Za-z-][0-9A-Za-z-]*))*))?(?:\+([0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*))?\z",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { DisallowNullSelectors } },
        AllowDuplicateProperties = false,
        // Newer feeds may add fields. Ignoring one can only broaden a target rule; meaning changes use Requires.
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Skip,
        Converters = { new SemanticVersionJsonConverter() }
    };

    /// <summary>
    /// Reads a dedicated advisory or update feed.
    /// </summary>
    /// <param name="json">The feed or saved snapshot.</param>
    /// <returns>The validated manifest.</returns>
    /// <exception cref="JsonException">The manifest is incomplete, invalid or unsupported.</exception>
    public static UpdateManifest Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.ValueKind == JsonValueKind.Object
            && !root.TryGetProperty("advisories", out _)
            && !root.TryGetProperty("availableReleases", out _)
            && root.TryGetProperty("releases", out _))
        {
            return ParseUpdateFeed(root);
        }

        return ParseAdvisoryFeed(root, null);
    }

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
        return ParseAdvisoryFeed(document.RootElement, reportInvalidReleases);
    }

    /// <summary>
    /// Reads the dedicated advisory feed. A broken candidate list cannot suppress valid warnings.
    /// </summary>
    /// <param name="json">The v1 advisory response.</param>
    /// <param name="reportInvalidReleases">Reports why no update can be recommended.</param>
    /// <returns>The validated warnings and any usable release candidates.</returns>
    /// <exception cref="JsonException">The warning snapshot is incomplete, invalid or unsupported.</exception>
    public static UpdateManifest ParseAdvisoryFeed(string json, Action<JsonException> reportInvalidReleases)
    {
        using var document = JsonDocument.Parse(json);
        return ParseAdvisoryFeed(document.RootElement, reportInvalidReleases);
    }

    private static UpdateManifest ParseAdvisoryFeed(JsonElement root, Action<JsonException>? reportInvalidReleases)
    {
        var feed = root.Deserialize<AdvisoryFeed>(Options)
            ?? throw new JsonException("Missing advisory feed.");
        if (!IsValidRevision(feed.Revision))
        {
            throw new JsonException("Invalid advisory revision.");
        }

        ValidateAdvisories(feed.SchemaVersion, feed.Advisories);
        ReleaseTarget[] releases;
        try
        {
            if (feed.AvailableReleases.ValueKind == JsonValueKind.Undefined)
            {
                throw new JsonException("Missing available releases.");
            }

            releases = ParseReleases(feed.AvailableReleases);
        }
        // Never treat a partial response as confirmation that all warnings were withdrawn.
        catch (JsonException ex) when (feed.Advisories.Length > 0 && reportInvalidReleases is not null)
        {
            reportInvalidReleases(ex);
            releases = [];
        }

        return new UpdateManifest(feed.SchemaVersion, releases, feed.Advisories);
    }

    private static UpdateManifest ParseUpdateFeed(JsonElement root)
    {
        var feed = root.Deserialize<ReleaseFeed>(Options)
            ?? throw new JsonException("Missing update feed.");
        if (!IsValidRevision(feed.Revision))
        {
            throw new JsonException("Invalid update revision.");
        }

        var releases = ParseReleases(feed.Releases);
        ValidateSchemaVersion(feed.SchemaVersion);
        return new UpdateManifest(feed.SchemaVersion, releases, []);
    }

    private static ReleaseTarget[] ParseReleases(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Array)
        {
            throw new JsonException(InvalidReleaseListMessage);
        }

        var releases = element.Deserialize<VersionedRelease[]>(Options)
            ?? throw new JsonException(InvalidReleaseListMessage);
        return FlattenAndValidateReleases(releases);
    }

    private static ReleaseTarget[] FlattenAndValidateReleases(VersionedRelease[] releases)
    {
        var seenVersions = new HashSet<string>(StringComparer.Ordinal);
        var flattened = new List<ReleaseTarget>();
        foreach (var (releaseIndex, release) in releases.Index())
        {
            if (release is null)
            {
                throw new JsonException($"Release [{releaseIndex}] must not be null.");
            }

            if (!IsIdentifier(release.Channel))
            {
                throw new JsonException($"Release [{releaseIndex}].channel must be a valid identifier.");
            }

            if (!TryParseSemanticVersion(release.Version, out var version))
            {
                throw new JsonException($"Release [{releaseIndex}].version must be a valid SemVer version.");
            }

            if (version.IsPrerelease && release.Channel == "stable")
            {
                throw new JsonException($"Release [{releaseIndex}] is a prerelease on the stable channel.");
            }

            if (release.Targets is null || release.Targets.Length == 0)
            {
                throw new JsonException($"Release [{releaseIndex}].targets must contain at least one target.");
            }

            if (!seenVersions.Add(SemVerComparer.GetPrecedenceKey(version)))
            {
                throw new JsonException($"Release [{releaseIndex}] duplicates an earlier version (ignoring build metadata).");
            }

            // Validate every entry before letting the feed confirm withdrawal, even for channels we cannot offer.
            var supportedChannel = release.Channel is "stable" or "preview";
            var seenTargets = new HashSet<(string Platform, string Architecture, string Framework, string Distribution)>();
            foreach (var (targetIndex, target) in release.Targets.Index())
            {
                if (!IsValidReleaseTarget(target))
                {
                    throw new JsonException(
                        $"Release [{releaseIndex}].targets[{targetIndex}] must have valid identifiers and an installation list.");
                }

                var publishedAt = ParseReleasePublicationTime(target.PublishedAt, releaseIndex, targetIndex);
                if (!seenTargets.Add((target.Platform, target.Architecture, target.Framework, target.Distribution)))
                {
                    throw new JsonException($"Release [{releaseIndex}].targets[{targetIndex}] duplicates an earlier target.");
                }

                if (target.Installations.Length == 0)
                {
                    if (supportedChannel)
                    {
                        flattened.Add(new ReleaseTarget(version, target.Platform, target.Architecture, target.Framework, target.Distribution)
                        {
                            Channel = release.Channel,
                            PublishedAt = publishedAt,
                            IsAvailable = false
                        });
                    }

                    continue;
                }

                var seenInstallations = new HashSet<string>(StringComparer.Ordinal);
                foreach (var (installationIndex, installation) in target.Installations.Index())
                {
                    if (installation is null || !IsIdentifier(installation))
                    {
                        throw new JsonException(
                            $"Release [{releaseIndex}].targets[{targetIndex}].installations[{installationIndex}] must be a valid identifier.");
                    }

                    if (!IsCompatibleReleaseInstallation(target, installation))
                    {
                        throw new JsonException(
                            $"Release [{releaseIndex}].targets[{targetIndex}].installations[{installationIndex}] is incompatible with its platform or distribution.");
                    }

                    if (!seenInstallations.Add(installation))
                    {
                        throw new JsonException(
                            $"Release [{releaseIndex}].targets[{targetIndex}].installations[{installationIndex}] duplicates an earlier installation method.");
                    }

                    if (supportedChannel)
                    {
                        flattened.Add(new ReleaseTarget(version, target.Platform, target.Architecture, target.Framework, target.Distribution, installation)
                        {
                            Channel = release.Channel,
                            PublishedAt = publishedAt
                        });
                    }
                }
            }
        }

        return flattened.ToArray();
    }

    private static bool IsValidReleaseTarget(ReleaseTargetFeed? target) =>
        target is not null
        && IsIdentifier(target.Platform)
        && IsIdentifier(target.Architecture)
        && IsIdentifier(target.Framework)
        && IsIdentifier(target.Distribution)
        && target.Installations is not null;

    private static bool IsCompatibleReleaseInstallation(ReleaseTargetFeed target, string installation)
    {
        if (installation is not ("installer" or "standalone" or "msix" or "appImage" or "deb"))
            return true;

        if (target.Distribution == "microsoftStore" && installation != "msix")
            return false;

        return target.Platform switch
        {
            "windows" => installation is "installer" or "standalone" or "msix",
            "linux" => installation is "appImage" or "deb",
            _ => true
        };
    }

    private static DateTimeOffset? ParseReleasePublicationTime(JsonElement element, int releaseIndex, int targetIndex)
    {
        if (element.ValueKind == JsonValueKind.Undefined)
            return null;

        if (element.ValueKind == JsonValueKind.String
            && element.Deserialize<string>(Options) is { } value
            && (value.EndsWith('Z') || value.EndsWith("+00:00", StringComparison.Ordinal))
            && element.TryGetDateTimeOffset(out var publishedAt))
        {
            return publishedAt;
        }

        throw new JsonException($"Release [{releaseIndex}].targets[{targetIndex}].publishedAt must be a UTC timestamp if provided.");
    }

    private static void ValidateAdvisories(int schemaVersion, CriticalAdvisory[] advisories)
    {
        ValidateSchemaVersion(schemaVersion);
        if (advisories is null)
        {
            throw new JsonException(InvalidAdvisoryMessage);
        }

        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var advisory in advisories)
        {
            if (advisory is null || !IsText(advisory.Id, 80))
            {
                throw new JsonException(InvalidAdvisoryMessage);
            }

            if (!seenIds.Add(advisory.Id))
            {
                throw new JsonException(InvalidAdvisoryMessage);
            }

            ValidateTargets(advisory.AffectedTargets);
            ValidateRequirements(advisory.Requires);
            ValidateText(advisory);
            ValidateVersionRange(advisory);
        }
    }

    private sealed record AdvisoryFeed(
        int SchemaVersion, string Revision, CriticalAdvisory[] Advisories, JsonElement AvailableReleases = default);

    private sealed record ReleaseFeed(int SchemaVersion, string Revision, JsonElement Releases);

    private sealed record VersionedRelease(string Version, string Channel, ReleaseTargetFeed[] Targets);

    private sealed record ReleaseTargetFeed(
        string Platform, string Architecture, string Framework, string Distribution, string[] Installations,
        JsonElement PublishedAt = default);

    /// <summary>
    /// Finds the newest eligible release not affected by any active advisory.
    /// </summary>
    /// <param name="installed">Current build including its installation method, if known.</param>
    /// <returns>The recommended version, or <see langword="null"/> if none qualifies.</returns>
    public NuGetVersion? Recommend(ReleaseTarget installed)
    {
        // Without understanding an advisory's conditions, no release can be shown to be safe from it.
        if (Advisories.Any(item => item.HasUnsupportedRequirements && item.Affects(installed)))
        {
            return null;
        }

        NuGetVersion? newest = null;
        foreach (var release in Releases)
        {
            if (!release.CanUpdate(installed)
                || (newest is not null && SemVerComparer.Compare(release.Version, newest) <= 0))
            {
                continue;
            }

            // An unknown package cannot justify a warning, but it cannot rule out a risk either.
            var candidate = installed with { Version = release.Version };
            if (!Advisories.Any(item => item.Matches(candidate, includeUncertainInstallation: true)))
            {
                newest = release.Version;
            }
        }

        return newest;
    }

    private static void ValidateSchemaVersion(int schemaVersion)
    {
        if (schemaVersion != 1)
        {
            throw new JsonException("Unsupported manifest.");
        }
    }

    private static bool IsValidRevision(string revision) => IsText(revision, 128);

    private static void DisallowNullSelectors(JsonTypeInfo type)
    {
        if (type.Type != typeof(AdvisoryTarget))
        {
            return;
        }

        // Missing fields are wildcards. A supplied field must have a value.
        foreach (var selector in type.Properties)
        {
            selector.IsSetNullable = false;
        }
    }

    private static void ValidateTargets(AdvisoryTarget[]? targets)
    {
        if (targets is null)
        {
            return;
        }

        if (targets.Length == 0 || !targets.All(IsValidTarget))
        {
            throw new JsonException(InvalidAdvisoryMessage);
        }
    }

    private static bool IsValidTarget(AdvisoryTarget? target)
    {
        if (target is null)
        {
            return false;
        }

        // A rule with only fields added by newer feeds keeps no known restriction and warns every build.
        string?[] fields = [target.Platform, target.Architecture, target.Framework, target.Distribution, target.Installation];
        return fields.All(field => field is null || IsIdentifier(field));
    }

    private static void ValidateRequirements(string[]? requirements)
    {
        if (requirements is null)
        {
            return;
        }

        if (requirements.Length == 0 || !requirements.All(requirement => requirement is not null && IsIdentifier(requirement)))
        {
            throw new JsonException(InvalidAdvisoryMessage);
        }
    }

    private static void ValidateText(CriticalAdvisory advisory)
    {
        if (!IsText(advisory.Title, 160) || !IsText(advisory.Message, 2000))
        {
            throw new JsonException(InvalidAdvisoryMessage);
        }

        if (advisory.Precautions is { } precautions && !IsText(precautions, 2000))
        {
            throw new JsonException(InvalidAdvisoryMessage);
        }
    }

    private static void ValidateVersionRange(CriticalAdvisory advisory)
    {
        var start = advisory.AffectedFrom;
        var end = advisory.AffectedBefore;
        var fix = advisory.FixedVersion;

        if (!IsValidSemanticVersion(start))
        {
            throw new JsonException(InvalidAdvisoryMessage);
        }

        if (end is not null && !IsLaterRelease(end, start))
        {
            throw new JsonException(InvalidAdvisoryMessage);
        }

        if (fix is null)
        {
            return;
        }

        if (!IsLaterRelease(fix, start))
        {
            throw new JsonException(InvalidAdvisoryMessage);
        }

        if (end is not null && SemVerComparer.Compare(fix, end) < 0)
        {
            throw new JsonException(InvalidAdvisoryMessage);
        }
    }

    private static bool IsLaterRelease(NuGetVersion version, NuGetVersion start) =>
        IsValidSemanticVersion(version) && SemVerComparer.Compare(version, start) > 0;

    private static bool IsValidSemanticVersion(NuGetVersion version) =>
        TryParseSemanticVersion(version.ToFullString(), out _);

    private static bool TryParseSemanticVersion(string value, [NotNullWhen(true)] out NuGetVersion? version)
    {
        if (!SemanticVersionPattern.IsMatch(value) || !NuGetVersion.TryParse(value, out version))
        {
            version = null;
            return false;
        }

        return true;
    }

    private static bool IsIdentifier(string value) =>
        value.Length is > 0 and <= 32 && value.All(char.IsAsciiLetterOrDigit);

    private static bool IsText(string value, int limit) => !string.IsNullOrWhiteSpace(value) && value.Length <= limit;

    private sealed class SemanticVersionJsonConverter : JsonConverter<NuGetVersion>
    {
        public override NuGetVersion Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType != JsonTokenType.String
                || !TryParseSemanticVersion(reader.GetString()!, out var version))
            {
                throw new JsonException("Invalid semantic version.");
            }

            return version;
        }

        public override void Write(Utf8JsonWriter writer, NuGetVersion value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.ToFullString());
    }
}
