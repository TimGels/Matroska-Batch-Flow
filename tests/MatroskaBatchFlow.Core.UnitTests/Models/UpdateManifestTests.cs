using System.Text.Json;
using System.Text.Json.Nodes;
using MatroskaBatchFlow.Core.Models;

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
        var target = new ReleaseTarget(new Version(1, 0, 0), platform, architecture, framework, distribution);
        Assert.Equal(expected, advisory.Affects(target));
        Assert.False(advisory.Affects(target with { Version = new Version(1, 1, 0) }));
    }

    [Fact]
    public void Recommend_DirectMsix_RequiresAnExplicitMsixRelease()
    {
        var installed = new ReleaseTarget(new Version(1, 0, 0), "windows", "x64", "winappsdk", "direct", "msix");
        var shared = installed with { Version = new Version(1, 2, 0), Installation = null };
        var store = installed with { Version = shared.Version, Distribution = "microsoftStore" };
        var manifest = new UpdateManifest(1, [shared, store], []);
        Assert.Null(manifest.Recommend(installed));

        var msix = installed with { Version = new Version(1, 1, 0) };
        var withMsix = manifest with { Releases = [shared, store, msix] };
        Assert.Equal(msix.Version, withMsix.Recommend(installed));
    }

    [Fact]
    public void Recommend_ConsidersOnlyCompatibleReleasesAndApplicableRisks()
    {
        var installed = new ReleaseTarget(new Version(1, 0, 0), "windows", "x64", "skia", "direct", "standalone");
        var next = installed with { Version = new Version(1, 1, 0), Installation = null };
        var other = next with { Version = new Version(1, 2, 0) };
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
        var installed = new ReleaseTarget(new Version(1, 0, 0), platform, "x64", framework, "direct");
        var next = installed with { Version = new Version(1, 1, 0) };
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
    [InlineData(null)]
    public void Parse_AcceptsKnownOrOmittedReleaseChannel(string? channel)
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
        var installed = new ReleaseTarget(new Version(1, 0, 0), "windows", "x64", "winappsdk", "direct", "installer");
        Assert.Null(manifest.Recommend(installed));

        feed["advisories"]!.AsArray().Clear();
        Assert.Throws<JsonException>(() => UpdateManifest.ParseAdvisoryFeed(feed.ToJsonString(), errors.Add));
    }

    private static JsonObject CreateAdvisoryFeed() => JsonNode.Parse("""
        {
          "schemaVersion": 1,
          "revision": "123",
          "availableReleases": [{
            "version":"1.1.0", "platform":"windows", "architecture":"x64", "framework":"winappsdk", "distribution":"direct"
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
}
