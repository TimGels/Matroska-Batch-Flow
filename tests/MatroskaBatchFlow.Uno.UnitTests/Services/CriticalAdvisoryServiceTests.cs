using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using MatroskaBatchFlow.Core.Models;
using MatroskaBatchFlow.Uno.Contracts.Services;
using MatroskaBatchFlow.Uno.Models;
using MatroskaBatchFlow.Uno.Services;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NuGet.Versioning;

namespace MatroskaBatchFlow.Uno.UnitTests.Services;

public sealed class CriticalAdvisoryServiceTests : IDisposable
{
    private const string Feed = """
        {
          "schemaVersion": 1,
          "revision": "a7f3c92",
          "availableReleases": [
            {"version":"1.2.3","channel":"preview","targets":[
              {"platform":"windows","architecture":"x64","framework":"winappsdk","distribution":"direct","installations":["installer","standalone"]}
            ]},
            {"version":"1.2.2","channel":"stable","targets":[
              {"platform":"windows","architecture":"x64","framework":"winappsdk","distribution":"direct","installations":["installer","standalone"]},
              {"platform":"windows","architecture":"x64","framework":"winappsdk","distribution":"microsoftStore","installations":["msix"]}
            ]},
            {"version":"1.2.4","channel":"stable","targets":[
              {"platform":"windows","architecture":"x64","framework":"winappsdk","distribution":"direct","installations":["installer","standalone"]}
            ]}
          ],
          "advisories": [
            {"id":"A", "affectedFrom":"1.2.0", "fixedVersion":"1.2.2", "title":"Risk A", "message":"Avoid A",
             "detailsUrl":"https://matroskabatchflow.com/advisories/A/"},
            {"id":"B", "affectedFrom":"1.2.2", "affectedBefore":"1.2.3", "title":"Risk B", "message":"Avoid B",
             "detailsUrl":"https://matroskabatchflow.com.evil.example/advisories/B"},
            {"id":"C", "affectedFrom":"1.2.4", "title":"Risk C", "message":"Avoid C"}
          ]
        }
        """;

    private const string EmptyFeed = """{"schemaVersion":1,"revision":"8cf19be","advisories":[],"availableReleases":[]}""";
    private readonly string _directory = Directory.CreateTempSubdirectory("mbf-advisories-").FullName;
    private readonly Clock _clock = new();
    private static readonly ReleaseTarget Installer = new(NuGetVersion.Parse("1.2.1"), "windows", "x64", "winappsdk", "direct", "installer");

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public async Task CheckAsync_LogsAnEmptyFeedAndARecentCacheHitAtInformation()
    {
        var logger = new RecordingLogger();
        var transport = new Transport { Body = EmptyFeed };
        using var service = Create(Installer, transport, logger: logger);

        await service.CheckAsync();
        await service.CheckAsync();

        Assert.Equal(1, transport.Requests);
        Assert.Equal([
            "Checking for critical advisories.",
            "Critical advisory feed received with 0 advisories.",
            "Critical advisory refresh skipped: the cached feed is still current."
        ], logger.Messages);
    }

    [Theory]
    [InlineData(false, "1.2.3")]
    [InlineData(true, "none (unsupported advisory requirements)")]
    public async Task CheckAsync_LogsTheRecommendationDecisionAtDebug(bool unsupportedRequirement, string recommendation)
    {
        var logger = new RecordingLogger(LogLevel.Debug);
        var transport = new Transport
        {
            Body = unsupportedRequirement
                ? FeedWith("advisories", "id", "A", risk => risk["requires"] = new JsonArray("newFeature"))
                : Feed
        };
        using var service = Create(Installer, transport, logger: logger);

        await service.CheckAsync();

        var evaluation = Assert.Single(logger.Messages,
            message => message.StartsWith("Critical advisory evaluation", StringComparison.Ordinal));
        Assert.Equal($"Critical advisory evaluation for 1.2.1: 1 of 3 advisories apply. Update recommendation: {recommendation}.", evaluation);
    }

    [Fact]
    public async Task CheckAsync_FromWorker_PublishesCachedFreshAndClearedWarningsOnTheUiThread()
    {
        using var first = Create(Installer);
        await first.CheckAsync();
        _clock.Now += TimeSpan.FromDays(1);

        var uiThread = Environment.CurrentManagedThreadId;
        var notifications = new List<(int Thread, int Count, bool HasLink)>();
        using var callbacks = new BlockingCollection<Action>();
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new UiContext(callbacks));
        Task worker;
        try
        {
            using var service = Create(Installer);
            service.WarningsChanged += (_, _) =>
            {
                var hasLink = service.Warnings.FirstOrDefault()?.DetailsUri is not null;
                notifications.Add((Environment.CurrentManagedThreadId, service.Warnings.Count, hasLink));
            };

            worker = Task.Run(async () =>
            {
                try
                {
                    await service.CheckAsync();
                    await service.SetEnabledAsync(false);
                }
                finally
                {
                    callbacks.CompleteAdding();
                }
            }, TestContext.Current.CancellationToken);

            foreach (var callback in callbacks.GetConsumingEnumerable(TestContext.Current.CancellationToken))
            {
                callback();
            }
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }

        await worker;
        Assert.Equal([(uiThread, 1, false), (uiThread, 1, true), (uiThread, 0, false)], notifications);
    }

    [Fact]
    public async Task CheckAsync_ReevaluatesCachedRangesAndAllCandidatesForEachInstallation()
    {
        var initial = new Transport();
        using var first = Create(Installer with { Version = NuGetVersion.Parse("1.2.0") }, initial);
        await first.CheckAsync();
        Assert.Equal(1, initial.Requests);
        Assert.Equal("https://matroskabatchflow.com/advisories/v1.json", initial.RequestUri?.AbsoluteUri);
        var warning = Assert.Single(first.Warnings);
        Assert.Equal("A", warning.Advisory.Id);
        Assert.Equal("https://matroskabatchflow.com/advisories/A/", warning.DetailsUri?.AbsoluteUri);
        Assert.Equal("https://matroskabatchflow.com/releases/1.2.3", warning.UpdateUri?.AbsoluteUri);

        var transport = new Transport();
        using var second = Create(Installer with { Version = NuGetVersion.Parse("1.2.2") }, transport);
        await second.CheckAsync();
        var next = Assert.Single(second.Warnings);
        Assert.Equal("B", next.Advisory.Id);
        Assert.Null(next.DetailsUri);
        Assert.Equal(NuGetVersion.Parse("1.2.3"), next.RecommendedVersion);
        Assert.Equal(0, transport.Requests);

        using var fixedBuild = Create(Installer with { Version = NuGetVersion.Parse("1.2.3") });
        await fixedBuild.CheckAsync();
        Assert.Empty(fixedBuild.Warnings);
    }

    [Fact]
    public async Task CheckAsync_RefreshesAllMatchingAdvisoriesEvenWithoutCompatibleDownloads()
    {
        var transport = new Transport
        {
            Body = FeedWith("advisories", "id", "C", risk => risk["affectedFrom"] = "1.2.0")
        };
        using var service = Create(Installer with { Framework = "skia", Installation = null }, transport);
        await service.CheckAsync();
        Assert.Equal(["A", "C"], service.Warnings.Select(w => w.Advisory.Id));
        Assert.All(service.Warnings, warning => Assert.Null(warning.UpdateUri));

        _clock.Now += TimeSpan.FromDays(1);
        transport.Body = FeedWith("advisories", "id", "A", risk => risk["message"] = "Corrected precautions");
        await service.CheckAsync();
        Assert.Equal("Corrected precautions", Assert.Single(service.Warnings).Advisory.Message);
    }

    [Fact]
    public async Task CheckAsync_AcceptsAFeedLargerThanTheFormerQuarterMebibyteLimit()
    {
        var feed = JsonNode.Parse(Feed)!.AsObject();
        var releases = feed["availableReleases"]!.AsArray();
        for (var patch = 0; patch < 10000; patch++)
        {
            var release = releases[0]!.DeepClone();
            release["version"] = $"0.0.{patch}";
            releases.Add(release);
        }

        var body = feed.ToJsonString();
        Assert.True(Encoding.UTF8.GetByteCount(body) > 1024 * 1024);
        using var service = Create(Installer, new Transport { Body = body });

        await service.CheckAsync();

        var warning = Assert.Single(service.Warnings);
        Assert.Equal("A", warning.Advisory.Id);
        Assert.Equal(NuGetVersion.Parse("1.2.3"), warning.RecommendedVersion);
    }

    [Fact]
    public async Task CheckAsync_OnlyOffersAConfirmedUnaffectedStoreVersion()
    {
        var transport = new Transport();
        using var service = Create(Installer with { Distribution = "microsoftStore", Installation = "msix" }, transport);
        await service.CheckAsync();
        Assert.Equal(1, transport.Requests);
        Assert.Equal("https://matroskabatchflow.com/advisories/v1.json", transport.RequestUri?.AbsoluteUri);
        Assert.Null(Assert.Single(service.Warnings).UpdateUri);

        _clock.Now += TimeSpan.FromDays(1);
        transport.Body = FeedWith("availableReleases", "version", "1.2.3", release =>
            release["targets"]!.AsArray().Add(JsonNode.Parse("""
                {"platform":"windows","architecture":"x64","framework":"winappsdk","distribution":"microsoftStore","installations":["msix"]}
                """)));
        await service.CheckAsync();
        var warning = Assert.Single(service.Warnings);
        Assert.Equal("https://apps.microsoft.com/detail/9N7D1LQR2WP2", warning.UpdateUri?.AbsoluteUri);
        Assert.NotNull(warning.DetailsUri);
    }

    [Fact]
    public async Task CheckAsync_SharedFeedSeparatesInstallerWarningsFromStandaloneRisks()
    {
        var transport = new Transport
        {
            Body = """
                {
                  "schemaVersion":1, "revision":"a7f3c92",
                  "availableReleases": [
                    {"version":"1.2.3","channel":"stable","targets":[
                      {"platform":"windows","architecture":"x64","framework":"winappsdk","distribution":"direct","installations":["installer","standalone"]}
                    ]}
                  ],
                  "advisories": [
                    {"id":"general","affectedFrom":"1.2.0","fixedVersion":"1.2.3","title":"Risk","message":"All builds"},
                    {"id":"setup","affectedFrom":"1.2.0","fixedVersion":"1.2.3","title":"Risk","message":"Setup",
                     "affectedTargets":[{"installation":"installer"}]},
                    {"id":"zip","affectedFrom":"1.2.3","title":"Risk","message":"ZIP",
                     "affectedTargets":[{"platform":"windows","installation":"standalone"}]}
                  ]
                }
                """
        };
        using var installed = Create(Installer, transport);
        await installed.CheckAsync();
        Assert.Equal(["general", "setup"], installed.Warnings.Select(w => w.Advisory.Id));
        Assert.All(installed.Warnings, warning => Assert.Equal(NuGetVersion.Parse("1.2.3"), warning.RecommendedVersion));

        foreach (var method in new string?[] { "standalone", null })
        {
            var cached = new Transport();
            using var copy = Create(Installer with { Installation = method }, cached);
            await copy.CheckAsync();
            var warning = Assert.Single(copy.Warnings);
            Assert.Equal("general", warning.Advisory.Id);
            Assert.Null(warning.UpdateUri);
            Assert.Equal(0, cached.Requests);
        }
    }

    [Theory]
    [InlineData("not JSON")]
    [InlineData("""{"schemaVersion":1,"revision":"123","releases":[]}""")]
    [InlineData("""{"schemaVersion":1,"advisories":[],"releases":[]}""")]
    [InlineData("""{"schemaVersion":1,"revision":"","advisories":[],"availableReleases":[]}""")]
    [InlineData("""{"schemaVersion":1,"revision":"123","advisories":[]}""")]
    [InlineData("""{"schemaVersion":1,"revision":"123","advisories":[null],"availableReleases":[]}""")]
    [InlineData("""{"schemaVersion":1,"revision":"123","advisories":null,"availableReleases":[]}""")]
    [InlineData("""{"schemaVersion":1,"revision":"123","advisories":[],"availableReleases":[{"version":"1.2.3","channel":"stable","platform":"windows","architecture":"x64","framework":"winappsdk","distribution":"direct","installation":"installer"}]}""")]
    [InlineData("""{"schemaVersion":2,"revision":"123","advisories":[],"availableReleases":[]}""")]
    [InlineData(null)]
    public async Task CheckAsync_RetainsWarningsAcrossFailuresUntilAValidWithdrawal(string? invalid)
    {
        using var first = Create(Installer);
        await first.CheckAsync();
        _clock.Now += TimeSpan.FromDays(1);
        var transport = new Transport { Body = invalid };
        using var service = Create(Installer, transport);
        await service.CheckAsync();
        var warning = Assert.Single(service.Warnings);
        Assert.Equal("Avoid A", warning.Advisory.Message);
        Assert.Equal("A", warning.Advisory.Id);
        Assert.Equal(NuGetVersion.Parse("1.2.0"), warning.Advisory.AffectedFrom);
        Assert.Equal(NuGetVersion.Parse("1.2.2"), warning.Advisory.FixedVersion);
        Assert.Null(warning.UpdateUri);
        Assert.Null(warning.DetailsUri);

        transport.Body = EmptyFeed;
        _clock.Now += TimeSpan.FromMinutes(119);
        await service.CheckAsync();
        Assert.Equal(1, transport.Requests);
        _clock.Now += TimeSpan.FromMinutes(1);
        await service.CheckAsync();
        Assert.Equal(2, transport.Requests);
        Assert.Empty(service.Warnings);
    }

    [Fact]
    public async Task CheckAsync_InvalidCandidatePreservesWarningsAndDetailsAcrossRestarts()
    {
        var transport = new Transport
        {
            Body = FeedWith("availableReleases", "version", "1.2.4", release => release["version"] = "invalid")
        };
        using var first = Create(Installer, transport);
        await first.CheckAsync();
        using var restarted = Create(Installer, transport);
        await restarted.CheckAsync();

        Assert.Equal(1, transport.Requests);
        foreach (var service in new[] { first, restarted })
        {
            var warning = Assert.Single(service.Warnings);
            Assert.Equal("A", warning.Advisory.Id);
            Assert.NotNull(warning.DetailsUri);
            Assert.Null(warning.UpdateUri);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("""
        ,"releases":[{"version":"1.2.2","channel":"stable","targets":[
          {"platform":"windows","architecture":"x64","framework":"winappsdk","distribution":"direct","installations":["installer"]}
        ]}]
        """)]
    [InlineData("""
        ,"availableReleases":[{"version":"1.2.2","channel":"stable","targets":[
          {"platform":"windows","architecture":"x64","framework":"winappsdk","distribution":"direct","installations":[null]}
        ]}]
        """)]
    public async Task CheckAsync_MissingOrInvalidCandidates_PreserveWarningsAfterOfflineRestart(string candidates)
    {
        var transport = new Transport
        {
            Body = $$"""
                {"schemaVersion":1,"revision":"123","advisories":[
                  {"id":"A","title":"Risk","message":"Avoid A","affectedFrom":"1.2.0","fixedVersion":"1.2.2"}
                ]{{candidates}}}
                """
        };
        using (var first = Create(Installer, transport))
        {
            await first.CheckAsync();
            Assert.Null(Assert.Single(first.Warnings).UpdateUri);
        }

        _clock.Now += TimeSpan.FromDays(2);
        var offline = new Transport { Body = null };
        using var restarted = Create(Installer, offline);
        await restarted.CheckAsync();

        Assert.Equal(1, offline.Requests);
        var warning = Assert.Single(restarted.Warnings);
        Assert.Equal("A", warning.Advisory.Id);
        Assert.Null(warning.UpdateUri);
    }

    [Fact]
    public async Task CheckAsync_Offline_RetainsCachedWarningsUntilAValidWithdrawal()
    {
        await Settings<UpdateCache>().UpdateAsync(cache => cache.ManifestJson = """
            {"schemaVersion":1,"revision":"123","availableReleases":[],"advisories":[
              {"id":"A","title":"Risk","message":"Avoid editing","affectedFrom":"1.2.0"}
            ]}
            """);
        var logger = new RecordingLogger();
        var transport = new Transport { Body = null };
        using var service = Create(Installer, transport, logger: logger);
        await service.CheckAsync();
        Assert.Equal("A", Assert.Single(service.Warnings).Advisory.Id);

        await service.CheckAsync();
        Assert.Equal(1, transport.Requests);
        Assert.Equal([
            "Checking for critical advisories.",
            "Critical advisory refresh failed. Keeping any previously validated warnings.",
            "Critical advisory refresh skipped: waiting to retry after a previous failure."
        ], logger.Messages);

        _clock.Now += TimeSpan.FromHours(2);
        transport.Body = EmptyFeed;
        await service.CheckAsync();
        Assert.Empty(service.Warnings);
        Assert.Equal(EmptyFeed, Settings<UpdateCache>().Value.ManifestJson);
    }

    [Fact]
    public async Task CheckAsync_SuccessAfterAnotherInstancesFailure_RestoresLinksAndNormalInterval()
    {
        using var offline = Create(Installer, new Transport { Body = null });
        var transport = new Transport { Hold = true };
        using var online = Create(Installer, transport);
        var refresh = online.CheckAsync();
        await transport.Started.Task.WaitAsync(TestContext.Current.CancellationToken);
        await offline.CheckAsync();
        _clock.Now += TimeSpan.FromMinutes(1);
        transport.Resume.SetResult();
        await refresh;

        _clock.Now += TimeSpan.FromHours(2);
        var next = new Transport();
        using var restarted = Create(Installer, next);
        await restarted.CheckAsync();

        Assert.Equal(0, next.Requests);
        Assert.NotNull(Assert.Single(restarted.Warnings).UpdateUri);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task CheckAsync_DelayedResponse_OnlyPublishesTheOtherInstancesNewerSnapshot(
        bool withdrawn, bool failed)
    {
        var previous = withdrawn ? Feed : EmptyFeed;
        var delayed = new Transport { Hold = true, Body = failed ? null : previous };

        using var slow = Create(Installer, delayed);
        var counts = new List<int>();
        slow.WarningsChanged += (_, _) => counts.Add(slow.Warnings.Count);
        var pending = slow.CheckAsync();
        await delayed.Started.Task.WaitAsync(TestContext.Current.CancellationToken);

        using var fast = Create(Installer, new Transport { Body = withdrawn ? EmptyFeed : Feed });
        await fast.CheckAsync();
        var accepted = Settings<UpdateCache>().Value;
        _clock.Now += TimeSpan.FromMinutes(1);
        delayed.Resume.SetResult();
        await pending;

        Assert.Equal(fast.Warnings.Select(w => w.Advisory.Id), slow.Warnings.Select(w => w.Advisory.Id));
        Assert.Equal(fast.Warnings.Select(w => w.UpdateUri), slow.Warnings.Select(w => w.UpdateUri));
        Assert.Equal(withdrawn ? Array.Empty<int>() : [1], counts);
        var saved = Settings<UpdateCache>().Value;
        Assert.Equal(accepted.ManifestJson, saved.ManifestJson);
        Assert.Equal(accepted.LastAttemptUtc, saved.LastAttemptUtc);
        Assert.False(saved.LastCheckFailed);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CheckAsync_UnsavedFeed_YieldsToAnInterveningRefresh(bool withdrawn)
    {
        using var initial = Create(Installer, new Transport { Body = EmptyFeed });
        await initial.CheckAsync();
        _clock.Now += TimeSpan.FromDays(1);
        var transport = new Transport();
        using var service = Create(Installer, transport, new FailingSave(Settings<UpdateCache>(), afterUpdate: true));
        await service.CheckAsync();
        Assert.Single(service.Warnings);

        // A confirmed withdrawal has the same JSON as the snapshot before the failed save.
        var newer = withdrawn ? EmptyFeed : FeedWith("advisories", "id", "A", risk => risk["message"] = "Updated risk");
        using var other = Create(Installer, new Transport { Body = newer });
        await other.CheckAsync();
        await service.CheckAsync();

        Assert.Equal(other.Warnings.Select(w => w.Advisory.Message), service.Warnings.Select(w => w.Advisory.Message));
        Assert.Equal(1, transport.Requests);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task CheckAsync_CacheSaveFails_RetainsDownloadedWarningThroughOfflineRechecks(
        bool afterUpdate, bool initialReadFails)
    {
        using var initial = Create(Installer, new Transport { Body = EmptyFeed });
        await initial.CheckAsync();
        _clock.Now += TimeSpan.FromDays(1);
        var transport = new Transport();
        var cache = new FailingSave(Settings<UpdateCache>(), afterUpdate) { FailRead = initialReadFails };
        using var service = Create(Installer, transport, cache);

        await service.CheckAsync();
        Assert.NotNull(Assert.Single(service.Warnings).UpdateUri);
        Assert.Equal(EmptyFeed, Settings<UpdateCache>().Value.ManifestJson);

        var cleared = false;
        service.WarningsChanged += (_, _) => cleared |= service.Warnings.Count == 0;
        _clock.Now += TimeSpan.FromDays(1);
        cache.FailRead = false;
        transport.Body = null;
        await service.CheckAsync();
        Assert.Equal(2, transport.Requests);
        Assert.Null(Assert.Single(service.Warnings).UpdateUri);
        await service.CheckAsync();
        Assert.Equal("A", Assert.Single(service.Warnings).Advisory.Id);
        Assert.False(cleared);
    }

    [Fact]
    public async Task CheckAsync_OfflineRecheckCannotReadSnapshot_DoesNotMistakeOldFeedForARefresh()
    {
        using var initial = Create(Installer, new Transport { Body = EmptyFeed });
        await initial.CheckAsync();
        _clock.Now += TimeSpan.FromDays(1);
        var cache = new FailingSave(Settings<UpdateCache>(), afterUpdate: true);
        var transport = new Transport();
        using var service = Create(Installer, transport, cache);
        await service.CheckAsync();

        cache.FailRead = true;
        transport.Body = null;
        await service.CheckAsync();

        Assert.Equal("A", Assert.Single(service.Warnings).Advisory.Id);
    }

    [Theory]
    [InlineData("""{"schemaVersion":2,"revision":"123","advisories":[],"availableReleases":[]}""")]
    [InlineData("""{"schemaVersion":1,"revision":"123","releases":[]}""")]
    [InlineData("""{"schemaVersion":1,"releases":[],"advisories":[]}""")]
    public async Task CheckAsync_InvalidManifestSavedDuringAFailedCheck_KeepsKnownRiskAcrossChecks(string invalid)
    {
        using var initial = Create(Installer);
        await initial.CheckAsync();
        _clock.Now += TimeSpan.FromDays(1);
        var transport = new Transport { Hold = true, Body = null };
        using var offline = Create(Installer, transport);
        var pending = offline.CheckAsync();
        await transport.Started.Task.WaitAsync(TestContext.Current.CancellationToken);
        await Settings<UpdateCache>().UpdateAsync(cache => cache.ManifestJson = invalid);
        transport.Resume.SetResult();
        await pending;

        Assert.Equal("A", Assert.Single(offline.Warnings).Advisory.Id);
        await offline.CheckAsync();
        Assert.Null(Assert.Single(offline.Warnings).UpdateUri);
        Assert.Equal(1, transport.Requests);
    }

    [Fact]
    public async Task SetEnabledAsync_Reenabling_ReloadsAnotherInstancesWithdrawalBeforeShowingWarnings()
    {
        var transport = new Transport();
        using var service = Create(Installer, transport);
        await service.CheckAsync();
        using var other = Create(Installer, new Transport { Body = EmptyFeed });
        await service.SetEnabledAsync(false);
        _clock.Now += TimeSpan.FromDays(1);
        await other.CheckAsync();

        var notifications = 0;
        service.WarningsChanged += (_, _) => notifications++;
        await service.SetEnabledAsync(true);
        await service.PendingCheck;

        Assert.Equal(0, notifications);
        Assert.Empty(service.Warnings);
        Assert.Equal(1, transport.Requests);
    }

    [Fact]
    public async Task SetEnabledAsync_Reenabling_UsesThePersistedFailureRetryInterval()
    {
        var transport = new Transport();
        using var service = Create(Installer, transport);
        await service.CheckAsync();
        await service.SetEnabledAsync(false);
        await Settings<UpdateCache>().UpdateAsync(cache => cache.LastCheckFailed = true);
        _clock.Now += TimeSpan.FromHours(2);
        transport.Body = EmptyFeed;

        await service.SetEnabledAsync(true);
        await service.PendingCheck;

        Assert.Equal(2, transport.Requests);
        Assert.Empty(service.Warnings);
    }

    [Fact]
    public async Task CheckAsync_ExpiredWarningIsAvailableBeforeNetworkAndRemovedBySuccessfulWithdrawal()
    {
        using var first = Create(Installer);
        await first.CheckAsync();
        _clock.Now += TimeSpan.FromDays(1);
        var transport = new Transport
        {
            Hold = true,
            Body = EmptyFeed
        };
        using var service = Create(Installer, transport);

        var refresh = service.CheckAsync();
        var cached = Assert.Single(service.Warnings);
        Assert.Equal("A", cached.Advisory.Id);
        Assert.Null(cached.UpdateUri);
        await transport.Started.Task.WaitAsync(TestContext.Current.CancellationToken);
        Assert.False(refresh.IsCompleted);

        transport.Resume.SetResult();
        await refresh;
        Assert.Empty(service.Warnings);
        Assert.Equal(1, transport.Requests);
    }

    [Fact]
    public async Task CheckAsync_CachedWarningSubscriber_JoinsTheRefreshAlreadyStarting()
    {
        using var initial = Create(Installer);
        await initial.CheckAsync();
        _clock.Now += TimeSpan.FromDays(1);
        var transport = new Transport { Hold = true };
        using var service = Create(Installer, transport);
        Task? joined = null;
        service.WarningsChanged += (_, _) => joined ??= service.CheckAsync();

        var refresh = service.CheckAsync();
        await transport.Started.Task.WaitAsync(TestContext.Current.CancellationToken);
        transport.Resume.SetResult();
        await refresh;

        Assert.Same(refresh, joined);
        Assert.Equal(1, transport.Requests);
    }

    [Fact]
    public async Task CheckAsync_ConcurrentWorkers_ShareOneCancelableRefresh()
    {
        var transport = new Transport { Hold = true };
        using var service = Create(Installer, transport);
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var workers = Enumerable.Range(0, 8).Select(_ => Task.Run(async () =>
        {
            await start.Task;
            return service.CheckAsync();
        }, TestContext.Current.CancellationToken)).ToArray();

        start.SetResult();
        var checks = await Task.WhenAll(workers);
        await transport.Started.Task.WaitAsync(TestContext.Current.CancellationToken);
        await service.SetEnabledAsync(false);
        transport.Resume.SetResult();
        await Task.WhenAll(checks);

        Assert.All(checks, check => Assert.Same(checks[0], check));
        Assert.Equal(1, transport.Requests);
        Assert.Empty(service.Warnings);
    }

    [Fact]
    public async Task SetEnabledAsync_OptOutCancelsSharedCheckAndSurvivesRestart()
    {
        var logger = new RecordingLogger();
        var transport = new Transport { Hold = true };
        using var service = Create(Installer, transport, logger: logger);
        var first = service.CheckAsync();
        Assert.Same(first, service.CheckAsync());
        await transport.Started.Task.WaitAsync(TestContext.Current.CancellationToken);
        await service.SetEnabledAsync(false);
        await first;
        Assert.Equal(1, transport.Requests);
        Assert.Empty(service.Warnings);

        var next = new Transport();
        using var restarted = Create(Installer, next, logger: logger);
        await restarted.CheckAsync();
        Assert.False(restarted.Enabled);
        Assert.Equal(0, next.Requests);
        Assert.Equal([
            "Checking for critical advisories.",
            "Critical advisory refresh canceled.",
            "Critical advisory check skipped: checks are disabled."
        ], logger.Messages);

        await restarted.SetEnabledAsync(true);
        await restarted.PendingCheck;
        Assert.Single(restarted.Warnings);
        await restarted.SetEnabledAsync(false);
        Assert.Empty(restarted.Warnings);
    }

    [Fact]
    public async Task SetEnabledAsync_OptOutDuringCacheSaveLogsCancellationWithoutPublishingWarnings()
    {
        var logger = new RecordingLogger();
        var cache = new PausedSave(Settings<UpdateCache>());
        using var service = Create(Installer, cache: cache, logger: logger);
        var warningChanges = 0;
        service.WarningsChanged += (_, _) => warningChanges++;

        var check = service.CheckAsync();
        await cache.Started.Task.WaitAsync(TestContext.Current.CancellationToken);
        try
        {
            await service.SetEnabledAsync(false);
        }
        finally
        {
            cache.Resume.TrySetResult();
        }
        await check;

        Assert.Equal([
            "Checking for critical advisories.",
            "Critical advisory feed received with 3 advisories.",
            "Critical advisory refresh canceled."
        ], logger.Messages);
        Assert.Equal(0, warningChanges);
        Assert.Empty(service.Warnings);
    }

    [Fact]
    public async Task CheckAsync_FutureFeedConditions_WarnTheWholeRangeWithoutUpdateLinksAcrossRestarts()
    {
        var transport = new Transport
        {
            Body = FeedWith("advisories", "id", "A", risk =>
            {
                risk["futureField"] = true;
                risk["requires"] = new JsonArray("futureCondition");
                risk["affectedTargets"] = JsonNode.Parse("""[{"platform":"linux"}]""");
            })
        };
        using var first = Create(Installer, transport);
        await first.CheckAsync();

        using var restarted = Create(Installer, new Transport());
        await restarted.CheckAsync();
        foreach (var service in new[] { first, restarted })
        {
            var warning = Assert.Single(service.Warnings);
            Assert.Equal("A", warning.Advisory.Id);
            Assert.Null(warning.UpdateUri);
        }
    }

    private static string FeedWith(string collection, string key, string value, Action<JsonObject> edit)
    {
        var feed = JsonNode.Parse(Feed)!.AsObject();
        var item = feed[collection]!.AsArray().Single(node => (string?)node![key] == value);
        edit(item!.AsObject());
        return feed.ToJsonString();
    }

    private CriticalAdvisoryService Create(
        ReleaseTarget installed, Transport? transport = null, ISnapshotStore<UpdateCache>? cache = null,
        ILogger<CriticalAdvisoryService>? logger = null) =>
        new(Settings<UserSettings>(), cache ?? Settings<UpdateCache>(), installed,
            transport ?? new Transport(), _clock, logger ?? NullLogger<CriticalAdvisoryService>.Instance);

    private WritableJsonSettings<T> Settings<T>() where T : class, new() =>
        new(NullLogger<WritableJsonSettings<T>>.Instance, Path.Combine(_directory, $"{typeof(T).Name}.json"));

    private sealed class RecordingLogger(LogLevel minimumLevel = LogLevel.Information) : ILogger<CriticalAdvisoryService>
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= minimumLevel && logLevel < LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel))
            {
                Messages.Add(formatter(state, exception));
            }
        }
    }

    private sealed class PausedSave(ISnapshotStore<UpdateCache> store) : ISnapshotStore<UpdateCache>
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Resume { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public UpdateCache Value => store.Value;

        public Task<UpdateCache> ReadSnapshotAsync() => store.ReadSnapshotAsync();

        public async Task UpdateSnapshotAsync(Action<UpdateCache> update)
        {
            Started.SetResult();
            await Resume.Task.WaitAsync(TestContext.Current.CancellationToken);
            await store.UpdateSnapshotAsync(update);
        }
    }

    private sealed class FailingSave(ISnapshotStore<UpdateCache> store, bool afterUpdate) : ISnapshotStore<UpdateCache>
    {
        private bool _failed;

        public bool FailRead { get; set; }
        public UpdateCache Value => store.Value;

        public Task<UpdateCache> ReadSnapshotAsync() => FailRead
            ? Task.FromException<UpdateCache>(new IOException("Cache busy"))
            : store.ReadSnapshotAsync();

        public Task UpdateSnapshotAsync(Action<UpdateCache> update)
        {
            if (_failed)
                return store.UpdateSnapshotAsync(update);

            _failed = true;
            if (afterUpdate)
            {
                update(Value);
            }

            throw new IOException("Cache unavailable");
        }
    }

    private sealed class UiContext(BlockingCollection<Action> callbacks) : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state) => callbacks.Add(() => d(state));
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UnixEpoch;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class Transport : HttpMessageHandler
    {
        public int Requests { get; private set; }
        public Uri? RequestUri { get; private set; }
        public string? Body { get; set; } = Feed;
        public bool Hold { get; init; }
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Resume { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests++;
            RequestUri = request.RequestUri;
            Started.TrySetResult();
            if (Hold)
            {
                await Resume.Task.WaitAsync(cancellationToken);
            }

            if (Body is null)
                throw new HttpRequestException("Offline");

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(Body, Encoding.UTF8, "application/json")
            };
        }
    }
}
