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
    [InlineData("macos", "x64", "skia", "direct", false)]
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
        var shared = installed with { Version = NuGetVersion.Parse("1.2.0"), Installation = null };
        var store = installed with { Version = shared.Version, Distribution = "microsoftStore" };
        var manifest = new UpdateManifest(1, [shared, store], []);
        Assert.Null(manifest.Recommend(installed));

        var msix = installed with { Version = NuGetVersion.Parse("1.1.0") };
        var withMsix = manifest with { Releases = [shared, store, msix] };
        Assert.Equal(msix.Version, withMsix.Recommend(installed));
    }

    [Fact]
    public void Recommend_ConsidersOnlyCompatibleReleasesAndApplicableRisks()
    {
        var installed = new ReleaseTarget(NuGetVersion.Parse("1.0.0"), "windows", "x64", "skia", "direct", "standalone");
        var next = installed with { Version = NuGetVersion.Parse("1.1.0"), Installation = null };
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
    [InlineData("windows", "dmg", true)]
    [InlineData("windows", "installer", false)]
    [InlineData("windows", "standalone", false)]
    [InlineData("linux", "deb", false)]
    [InlineData("linux", "msix", true)]
    [InlineData("macos", "dmg", false)]
    public void Recommend_UnlabelledCopy_OnlyWithholdsUpdatesForPossiblePackages(
        string platform, string installation, bool canRecommend)
    {
        var framework = platform == "windows" ? "winappsdk" : "skia";
        var installed = new ReleaseTarget(NuGetVersion.Parse("1.0.0"), platform, "x64", framework, "direct");
        var next = installed with { Version = NuGetVersion.Parse("1.1.0") };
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

    [Theory]
    [InlineData("nightly")]
    [InlineData("")]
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
    [InlineData("[{}]")]
    [InlineData("[null]")]
    [InlineData("""[{"instalation":"installer"}]""")]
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
    public void Parse_RejectsUnknownAdvisoryFields()
    {
        var feed = CreateAdvisoryFeed();
        feed["advisories"]![0]!["futureField"] = true;

        Assert.Throws<JsonException>(() => UpdateManifest.Parse(feed.ToJsonString()));
    }
}
