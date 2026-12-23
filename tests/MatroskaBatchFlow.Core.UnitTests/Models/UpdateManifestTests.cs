using System.Text.Json;
using System.Text.Json.Nodes;
using MatroskaBatchFlow.Core.Models;
using NuGet.Versioning;

namespace MatroskaBatchFlow.Core.UnitTests.Models;

public sealed class UpdateManifestTests
{
    [Theory]
    [InlineData("linux", "x64", "skia", "direct", true)]
    [InlineData("linux", "arm64", "skia", "direct", false)]
    [InlineData("windows", "x64", "winappsdk", "direct", false)]
    [InlineData("windows", "x64", "winappsdk", "microsoftStore", true)]
    public void Affects_RequiresAllFieldsWithinOneOfTheListedTargets(
        string platform, string architecture, string framework, string distribution, bool expected)
    {
        var manifest = UpdateManifest.Parse("""
            {
              "schemaVersion": 1,
              "revision": "123",
              "availableReleases": [],
              "advisories": [{
                "id":"A", "title":"Risk", "message":"Example", "affectedFrom":"1.0.0", "affectedBefore":"1.1.0",
                "affectedTargets":[{"platform":"linux","architecture":"x64","framework":"skia"},{"distribution":"microsoftStore"}]
              }]
            }
            """);
        var advisory = Assert.Single(manifest.Advisories);
        var target = new ReleaseTarget(NuGetVersion.Parse("1.0.0"), platform, architecture, framework, distribution);
        Assert.Equal(expected, advisory.Affects(target));
        Assert.False(advisory.Affects(target with { Version = NuGetVersion.Parse("1.1.0") }));
    }

    [Fact]
    public void Recommend_DirectMsix_RequiresAnExplicitMsixRelease()
    {
        var installed = new ReleaseTarget(NuGetVersion.Parse("1.0.0"), "windows", "x64", "winappsdk", "direct", "msix");
        var installer = installed with { Version = NuGetVersion.Parse("1.2.0"), Installation = "installer" };
        var store = installed with { Version = installer.Version, Distribution = "microsoftStore" };
        var manifest = new UpdateManifest(1, [installer, store], []);
        Assert.Null(manifest.Recommend(installed));

        var msix = installed with { Version = NuGetVersion.Parse("1.1.0") };
        var withMsix = manifest with { Releases = [installer, store, msix] };
        Assert.Equal(msix.Version, withMsix.Recommend(installed));
    }

    [Fact]
    public void Recommend_ConsidersOnlyCompatibleReleasesAndApplicableRisks()
    {
        var installed = new ReleaseTarget(NuGetVersion.Parse("1.0.0"), "windows", "x64", "skia", "direct", "standalone");
        var next = installed with { Version = NuGetVersion.Parse("1.1.0") };
        var other = next with { Version = NuGetVersion.Parse("1.2.0") };
        var risk = new CriticalAdvisory("B", other.Version, "Risk", "Example")
        {
            AffectedTargets = [new(Framework: "skia")]
        };
        var manifest = new UpdateManifest(1, [
            other with { Platform = "linux" },
            other with { Framework = "winappsdk" },
            other with { Architecture = "arm64" },
            other with { Distribution = "microsoftStore" },
            other with { Installation = "installer" },
            next
        ], []);
        Assert.Equal(next.Version, manifest.Recommend(installed));
        Assert.Null(manifest.Recommend(installed with { Version = next.Version }));

        var checkedReleases = manifest with { Releases = [other], Advisories = [risk] };
        Assert.Null(checkedReleases.Recommend(installed));
        var unrelatedRisk = risk with { AffectedTargets = [new(Framework: "winappsdk")] };
        var unaffected = checkedReleases with { Advisories = [unrelatedRisk] };
        Assert.Equal(other.Version, unaffected.Recommend(installed));
    }

    [Theory]
    [InlineData("windows", "deb", true)]
    [InlineData("windows", "appImage", true)]
    [InlineData("windows", "installer", false)]
    [InlineData("windows", "standalone", false)]
    [InlineData("linux", "deb", false)]
    [InlineData("linux", "msix", true)]
    public void Recommend_UnlabelledCopy_OnlyWithholdsUpdatesForPossiblePackages(
        string platform, string installation, bool canRecommend)
    {
        var framework = platform == "windows" ? "winappsdk" : "skia";
        var installed = new ReleaseTarget(NuGetVersion.Parse("1.0.0"), platform, "x64", framework, "direct");
        var next = installed with
        {
            Version = NuGetVersion.Parse("1.1.0"),
            Installation = platform == "windows" ? "installer" : "deb"
        };
        var risk = new CriticalAdvisory("A", installed.Version, "Risk", "Example")
        {
            AffectedTargets = [new(Installation: installation)]
        };
        var manifest = new UpdateManifest(1, [next], [risk]);

        Assert.False(risk.Affects(installed));
        Assert.Equal(canRecommend ? next.Version : null, manifest.Recommend(installed));
    }

    [Theory]
    [InlineData("stable")]
    [InlineData("preview")]
    public void Parse_AcceptsKnownReleaseChannels(string channel)
    {
        var feed = CreateAdvisoryFeed();
        if (channel is not null)
        {
            feed["availableReleases"]![0]!["channel"] = channel;
        }

        var manifest = UpdateManifest.Parse(feed.ToJsonString());
        Assert.Equal(channel, Assert.Single(manifest.Releases).Channel);
    }

    [Fact]
    public void Parse_SkipsReleasesFromChannelsThisBuildDoesNotFollow()
    {
        var feed = CreateAdvisoryFeed();
        feed["advisories"]!.AsArray().Clear();
        var nightly = feed["availableReleases"]![0]!.DeepClone();
        nightly["version"] = "1.2.0-nightly.1";
        nightly["channel"] = "nightly";
        feed["availableReleases"]!.AsArray().Add(nightly);

        var manifest = UpdateManifest.Parse(feed.ToJsonString());
        Assert.Equal("stable", Assert.Single(manifest.Releases).Channel);
    }

    [Theory]
    [InlineData("[]", "Release [0].targets must contain at least one target.")]
    [InlineData("[null]", "Release [0].targets[0] must have valid identifiers")]
    [InlineData("""[{"platform":"windows","architecture":"x64","framework":"winappsdk","distribution":"direct","installations":[null]}]""",
        "Release [0].targets[0].installations[0] must be a valid identifier.")]
    public void ParseAdvisoryFeed_InvalidTargetsOnUnknownChannelCannotConfirmWithdrawal(string targets, string diagnostic)
    {
        var feed = CreateAdvisoryFeed();
        var candidate = feed["availableReleases"]![0]!;
        candidate["channel"] = "nightly";
        candidate["targets"] = JsonNode.Parse(targets);

        var errors = new List<JsonException>();
        var manifest = UpdateManifest.ParseAdvisoryFeed(feed.ToJsonString(), errors.Add);
        Assert.StartsWith(diagnostic, Assert.Single(errors).Message);
        Assert.Single(manifest.Advisories);
        Assert.Empty(manifest.Releases);

        feed["advisories"]!.AsArray().Clear();
        Assert.Throws<JsonException>(() => UpdateManifest.ParseAdvisoryFeed(feed.ToJsonString(), errors.Add));
    }

    [Theory]
    [InlineData("windows", "direct", "deb")]
    [InlineData("linux", "direct", "msix")]
    [InlineData("linux", "microsoftStore", "msix")]
    [InlineData("windows", "microsoftStore", "installer")]
    public void ParseAdvisoryFeed_IncompatibleKnownInstallationCannotConfirmWithdrawal(
        string platform, string distribution, string installation)
    {
        var feed = CreateAdvisoryFeed();
        var target = feed["availableReleases"]![0]!["targets"]![0]!;
        target["platform"] = platform;
        target["distribution"] = distribution;
        target["installations"] = new JsonArray(installation);

        AssertInvalidCandidatesCannotConfirmWithdrawal(feed);
    }

    [Theory]
    [InlineData("windows", "microsoftStore", "futurePackage")]
    [InlineData("futureOs", "direct", "deb")]
    [InlineData("windows", "futureStore", "installer")]
    public void Parse_AcceptsFutureInstallationAndTargetIdentifiers(string platform, string distribution, string installation)
    {
        var feed = CreateAdvisoryFeed();
        var target = feed["availableReleases"]![0]!["targets"]![0]!;
        target["platform"] = platform;
        target["distribution"] = distribution;
        target["installations"] = new JsonArray(installation);
        feed["advisories"]!.AsArray().Clear();

        var manifest = UpdateManifest.Parse(feed.ToJsonString());

        Assert.Equal(installation, Assert.Single(manifest.Releases).Installation);
        Assert.Empty(manifest.Advisories);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("2026-12-01T00:00:00Z")]
    [InlineData("2026-12-01T00:00:00+00:00")]
    public void Parse_AcceptsOmittedOrUtcReleasePublicationTime(string? publishedAt)
    {
        var feed = CreateAdvisoryFeed();
        if (publishedAt is not null)
        {
            feed["availableReleases"]![0]!["targets"]![0]!["publishedAt"] = publishedAt;
        }

        feed["advisories"]!.AsArray().Clear();
        var manifest = UpdateManifest.Parse(feed.ToJsonString());
        var expected = publishedAt is null ? (DateTimeOffset?)null : new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

        Assert.Equal(expected, Assert.Single(manifest.Releases).PublishedAt);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("2026-12-01T01:00:00+01:00")]
    [InlineData("2026-12-01T00:00:00")]
    public void ParseAdvisoryFeed_InvalidPublicationTimeCannotConfirmWithdrawal(string? publishedAt)
    {
        var feed = CreateAdvisoryFeed();
        feed["availableReleases"]![0]!["targets"]![0]!["publishedAt"] = publishedAt;

        AssertInvalidCandidatesCannotConfirmWithdrawal(feed);
    }

    private static void AssertInvalidCandidatesCannotConfirmWithdrawal(JsonObject feed)
    {
        var errors = new List<JsonException>();
        var manifest = UpdateManifest.ParseAdvisoryFeed(feed.ToJsonString(), errors.Add);
        Assert.Single(errors);
        Assert.Single(manifest.Advisories);
        Assert.Empty(manifest.Releases);

        feed["advisories"]!.AsArray().Clear();
        Assert.Throws<JsonException>(() => UpdateManifest.ParseAdvisoryFeed(feed.ToJsonString(), errors.Add));
    }

    [Fact]
    public void ParseAdvisoryFeed_InvalidUnicodeInPublicationTimePreservesWarnings()
    {
        var feed = CreateAdvisoryFeed();
        feed["availableReleases"]![0]!["targets"]![0]!["publishedAt"] = "timestamp";
        var json = feed.ToJsonString().Replace("\"timestamp\"", "\"\\uDC00\"", StringComparison.Ordinal);
        var errors = new List<JsonException>();

        var manifest = UpdateManifest.ParseAdvisoryFeed(json, errors.Add);

        Assert.Single(errors);
        Assert.Single(manifest.Advisories);
        Assert.Empty(manifest.Releases);
    }

    [Theory]
    [InlineData("1.2.3\n", "stable")]
    [InlineData("invalid", "nightly")]
    [InlineData("1.2.3-beta.1", "stable")]
    public void ParseAdvisoryFeed_InvalidCandidateVersionCannotConfirmWithdrawal(string version, string channel)
    {
        var feed = CreateAdvisoryFeed();
        var candidate = feed["availableReleases"]![0]!;
        candidate["version"] = version;
        candidate["channel"] = channel;

        var errors = new List<JsonException>();
        var manifest = UpdateManifest.ParseAdvisoryFeed(feed.ToJsonString(), errors.Add);
        Assert.Single(errors);
        Assert.Single(manifest.Advisories);
        Assert.Empty(manifest.Releases);

        feed["advisories"]!.AsArray().Clear();
        Assert.Throws<JsonException>(() => UpdateManifest.ParseAdvisoryFeed(feed.ToJsonString(), errors.Add));
    }

    [Theory]
    [InlineData("")]
    [InlineData("nightly-build")]
    [InlineData(null)]
    public void ParseAdvisoryFeed_InvalidChannelPreservesWarningsButCannotConfirmWithdrawal(string? channel)
    {
        var feed = CreateAdvisoryFeed();
        feed["availableReleases"]![0]!["channel"] = channel;
        var json = feed.ToJsonString();
        Assert.Throws<JsonException>(() => UpdateManifest.Parse(json));

        var errors = new List<JsonException>();
        var manifest = UpdateManifest.ParseAdvisoryFeed(json, errors.Add);
        Assert.Single(errors);
        Assert.Equal("A", Assert.Single(manifest.Advisories).Id);
        var installed = new ReleaseTarget(NuGetVersion.Parse("1.0.0"), "windows", "x64", "winappsdk", "direct", "installer");
        Assert.Null(manifest.Recommend(installed));

        feed["advisories"]!.AsArray().Clear();
        Assert.Throws<JsonException>(() => UpdateManifest.ParseAdvisoryFeed(feed.ToJsonString(), errors.Add));
    }

    private static JsonObject CreateAdvisoryFeed() => JsonNode.Parse("""
        {
          "schemaVersion": 1,
          "revision": "123",
          "availableReleases": [{
            "version":"1.1.0", "channel":"stable",
            "targets":[{"platform":"windows", "architecture":"x64", "framework":"winappsdk", "distribution":"direct", "installations":["installer"]}]
          }],
          "advisories": [{
            "id":"A", "title":"Risk", "message":"Example", "affectedFrom":"1.0.0", "fixedVersion":"1.1.0"
          }]
        }
        """)!.AsObject();

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("[null]")]
    [InlineData("""[{"architecture":""}]""")]
    [InlineData("""[{"platform":"windows","installation":null}]""")]
    [InlineData("""[{"platform":null,"framework":"skia"}]""")]
    public void Parse_RejectsBrokenTargetingRatherThanBroadcastingOrLosingWarnings(string targets)
    {
        var json = $$"""
            {
              "schemaVersion":1,"revision":"123","availableReleases":[],
              "advisories":[{"id":"A","title":"Risk","message":"Example","affectedFrom":"1.0.0","affectedTargets":{{targets}} }]
            }
            """;
        Assert.Throws<JsonException>(() => UpdateManifest.Parse(json));
    }

    [Fact]
    public void Recommend_UsesSemVerPrereleaseOrderingAndGroupedTargetInstallations()
    {
        var feed = """
            {
              "schemaVersion":1,
              "revision":"123",
              "releases":[
                {"version":"1.32.6-beta.2","channel":"preview","futureReleaseField":true,"targets":[
                  {"platform":"windows","architecture":"x64","framework":"winappsdk","distribution":"direct","installations":["installer","standalone"],"futureTargetField":"ignored"}
                ]},
                {"version":"1.32.6-beta.10","channel":"preview","targets":[
                  {"platform":"windows","architecture":"x64","framework":"winappsdk","distribution":"direct","installations":["installer"]}
                ]},
                {"version":"1.32.6","channel":"stable","targets":[
                  {"platform":"windows","architecture":"x64","framework":"winappsdk","distribution":"direct","installations":["installer"]}
                ]}
              ]
            }
            """;
        var manifest = UpdateManifest.Parse(feed);
        var installed = new ReleaseTarget(
            NuGetVersion.Parse("1.32.6-beta.1"), "windows", "x64", "winappsdk", "direct", "installer");

        Assert.Equal(4, manifest.Releases.Length);
        Assert.Equal("1.32.6", manifest.Recommend(installed)?.ToNormalizedString());

        var risk = new CriticalAdvisory("A", NuGetVersion.Parse("1.32.6"), "Risk", "Example");
        var protectedManifest = manifest with { Advisories = [risk] };
        Assert.Equal("1.32.6-beta.10", protectedManifest.Recommend(installed)?.ToNormalizedString());
    }

    [Fact]
    public void Parse_RetainsUnavailableReleaseVersionsWithoutRecommendingThem()
    {
        var feed = """
            {
              "schemaVersion":1,
              "revision":"123",
              "releases":[{
                "version":"1.0.0",
                "channel":"stable",
                "targets":[{"platform":"windows","architecture":"x64","framework":"winappsdk","distribution":"direct","installations":[]}]
              }]
            }
            """;

        var manifest = UpdateManifest.Parse(feed);
        var historicalVersion = Assert.Single(manifest.Releases);
        var installed = historicalVersion with { Version = NuGetVersion.Parse("0.9.0"), IsAvailable = true };

        Assert.False(historicalVersion.IsAvailable);
        Assert.Null(manifest.Recommend(installed));
    }

    [Theory]
    [InlineData("""[{"platform":"windows","architecture":"x64","framework":"winappsdk","distribution":"direct","installations":["installer"]},{"platform":"windows","architecture":"x64","framework":"winappsdk","distribution":"direct","installations":["standalone"]}]""")]
    [InlineData("""[{"platform":"windows","architecture":"x64","framework":"winappsdk","distribution":"direct","installations":["installer","installer"]}]""")]
    public void Parse_RejectsDuplicateTargetIdentitiesOrInstallations(string targets)
    {
        var feed = $$"""
            {
              "schemaVersion":1,
              "revision":"123",
              "releases":[{
                "version":"1.0.0",
                "channel":"stable",
                "targets":{{targets}}
              }]
            }
            """;

        Assert.Throws<JsonException>(() => UpdateManifest.Parse(feed));
    }

    [Fact]
    public void Recommend_UsesCaseSensitiveSemVerPrereleaseIdentifiers()
    {
        var installed = new ReleaseTarget(
            NuGetVersion.Parse("1.0.0-ALPHA"), "windows", "x64", "winappsdk", "direct", "installer");
        var beta = installed with { Version = NuGetVersion.Parse("1.0.0-BETA") };
        var alpha = installed with { Version = NuGetVersion.Parse("1.0.0-alpha") };
        var manifest = new UpdateManifest(1, [beta, alpha], []);

        Assert.Equal(alpha.Version, manifest.Recommend(installed));
    }

    [Fact]
    public void Recommend_AcceptsHyphenatedSemVerPrereleaseIdentifiers()
    {
        var installed = new ReleaseTarget(
            NuGetVersion.Parse("1.32.6-beta-1"), "windows", "x64", "winappsdk", "direct", "installer");
        var candidate = installed with { Version = NuGetVersion.Parse("1.32.6-beta-2") };
        var manifest = new UpdateManifest(1, [candidate], []);

        Assert.Equal(candidate.Version, manifest.Recommend(installed));
    }

    [Theory]
    [InlineData("01.2.3")]
    [InlineData("1.02.3")]
    [InlineData("1.2.03")]
    [InlineData("1.2.3-beta.01")]
    public void Parse_RejectsNonSemVerVersionStrings(string version)
    {
        var feed = $$"""
            {
              "schemaVersion":1,"revision":"123",
              "releases":[{"version":"{{version}}","channel":"preview","targets":[
                {"platform":"windows","architecture":"x64","framework":"winappsdk","distribution":"direct","installations":["installer"]}
              ]}]
            }
            """;

        Assert.Throws<JsonException>(() => UpdateManifest.Parse(feed));
    }

    [Fact]
    public void Parse_AcceptsMaximumCoreComponentsAndLargerNumericPrerelease()
    {
        const string version = "2147483647.2147483647.2147483647-beta.2147483648";
        var feed = CreateAdvisoryFeed();
        feed["advisories"]![0]!["fixedVersion"] = version;

        var advisory = Assert.Single(UpdateManifest.Parse(feed.ToJsonString()).Advisories);

        Assert.Equal(version, advisory.FixedVersion?.ToNormalizedString());
    }

    [Theory]
    [InlineData("2147483648.0.0")]
    [InlineData("1.2147483648.0")]
    [InlineData("1.0.2147483648")]
    public void Parse_RejectsAdvisoryVersionWithOutOfRangeCoreComponent(string version)
    {
        var feed = CreateAdvisoryFeed();
        feed["advisories"]![0]!["fixedVersion"] = version;

        Assert.Throws<JsonException>(() => UpdateManifest.Parse(feed.ToJsonString()));
    }

    [Fact]
    public void Parse_IgnoresUnknownFieldsByWideningTargetRules()
    {
        var feed = CreateAdvisoryFeed();
        feed["futureFeedField"] = true;
        feed["advisories"]![0]!["futureField"] = true;
        feed["advisories"]![0]!["affectedTargets"] = JsonNode.Parse("""
            [{"platform":"linux","futureTargetField":"x"},{"futureTargetField":"y"}]
            """);

        var advisory = Assert.Single(UpdateManifest.Parse(feed.ToJsonString()).Advisories);
        var windows = new ReleaseTarget(NuGetVersion.Parse("1.0.0"), "windows", "x64", "winappsdk", "direct", "installer");
        Assert.True(advisory.Affects(windows));
    }

    [Fact]
    public void Parse_UnsupportedRequirementWarnsTheWholeRangeAndWithholdsRecommendations()
    {
        var feed = CreateAdvisoryFeed();
        feed["availableReleases"]![0]!["version"] = "1.2.0";
        feed["advisories"]![0]!["requires"] = new JsonArray("futureCondition");
        feed["advisories"]![0]!["affectedTargets"] = JsonNode.Parse("""[{"platform":"linux"}]""");

        var manifest = UpdateManifest.Parse(feed.ToJsonString());
        var installed = new ReleaseTarget(NuGetVersion.Parse("1.0.0"), "windows", "x64", "winappsdk", "direct", "installer");
        var advisory = Assert.Single(manifest.Advisories);
        Assert.True(advisory.Affects(installed));
        Assert.False(advisory.Affects(installed with { Version = NuGetVersion.Parse("1.1.0") }));
        Assert.Null(manifest.Recommend(installed));
        Assert.Equal(NuGetVersion.Parse("1.2.0"), manifest.Recommend(installed with { Version = NuGetVersion.Parse("1.1.0") }));
        Assert.Equal(NuGetVersion.Parse("1.2.0"), (manifest with { Advisories = [] }).Recommend(installed));
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("[\"\"]")]
    [InlineData("[null]")]
    [InlineData("\"futureCondition\"")]
    public void Parse_RejectsMalformedRequirements(string requires)
    {
        var feed = CreateAdvisoryFeed();
        feed["advisories"]![0]!["requires"] = JsonNode.Parse(requires);

        Assert.Throws<JsonException>(() => UpdateManifest.Parse(feed.ToJsonString()));
    }
}
