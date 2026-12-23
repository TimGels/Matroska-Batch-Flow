using System.Net.Http;
using System.Text;
using System.Text.Json;
using MatroskaBatchFlow.Core.Services;
using MatroskaBatchFlow.Uno.Contracts.Services;
using MatroskaBatchFlow.Uno.Helpers;
using MatroskaBatchFlow.Uno.Models;

namespace MatroskaBatchFlow.Uno.Services;

/// <summary>
/// Shares a bounded startup request and retains validated warnings when the website is unavailable.
/// </summary>
/// <remarks>
/// Check outcomes are logged at Information, with evaluation results and refresh failure exceptions at Debug.
/// </remarks>
public sealed partial class CriticalAdvisoryService : ICriticalAdvisoryService, IDisposable
{
    // Installed copies keep this limit forever, so it leaves ample room for the feed to grow.
    private const int MaxFeedBytes = 4 * 1024 * 1024;

    private readonly IWritableSettings<UserSettings> _settings;
    private readonly ISnapshotStore<UpdateCache> _cache;
    private readonly ReleaseTarget _installed;
    private readonly HttpClient _client;
    private readonly TimeProvider _clock;
    private readonly ILogger<CriticalAdvisoryService> _logger;
    private readonly SynchronizationContext? _uiContext = SynchronizationContext.Current;
    private readonly TaskFactory? _uiTasks;
    private readonly Lock _stateLock = new();
    private CancellationTokenSource? _pending;
    private UpdateManifest? _lastValidManifest;
    private CacheStamp? _unsavedAgainst;

    /// <summary>
    /// Initializes the checker on the UI thread so warning changes return to its synchronization context.
    /// </summary>
    /// <param name="settings">User preferences.</param>
    /// <param name="cache">Advisory snapshot shared by application instances.</param>
    /// <param name="installed">Running build and installation method.</param>
    /// <param name="handler">Transport owned by the checker.</param>
    /// <param name="clock">Clock for successful check and failure retry intervals.</param>
    /// <param name="logger">Diagnostic logger.</param>
    public CriticalAdvisoryService(
        IWritableSettings<UserSettings> settings, ISnapshotStore<UpdateCache> cache,
        ReleaseTarget installed, HttpMessageHandler handler,
        TimeProvider clock, ILogger<CriticalAdvisoryService> logger)
    {
        _settings = settings;
        _cache = cache;
        _installed = installed;
        _clock = clock;
        _logger = logger;
        _lastValidManifest = ReadCache(cache.Value.ManifestJson);
        if (_uiContext is not null)
        {
            _uiTasks = new TaskFactory(TaskScheduler.FromCurrentSynchronizationContext());
        }

        _client = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(30),
            MaxResponseContentBufferSize = MaxFeedBytes
        };
        Enabled = settings.Value.UI.CheckForCriticalAdvisories;
    }

    /// <inheritdoc />
    public bool Enabled { get; private set; }

    /// <inheritdoc />
    public IReadOnlyList<AdvisoryWarning> Warnings { get; private set; } = [];

    /// <inheritdoc />
    public event EventHandler? WarningsChanged;

    /// <inheritdoc />
    public Task PendingCheck { get; private set; } = Task.CompletedTask;

    /// <inheritdoc />
    public Task SetEnabledAsync(bool enabled)
    {
        Task save;
        lock (_stateLock)
        {
            Enabled = enabled;
            if (!enabled)
            {
                _pending?.Cancel();
                PendingCheck = Task.CompletedTask;
            }

            save = _settings.UpdateAsync(settings => settings.UI.CheckForCriticalAdvisories = enabled);
        }

        if (enabled)
        {
            _ = CheckAsync();
            return save;
        }

        return Task.WhenAll(save, PublishAsync(null, refreshToken: null));
    }

    /// <inheritdoc />
    public Task CheckAsync()
    {
        TaskCompletionSource<Task> start;
        CancellationToken token;
        Task check;
        lock (_stateLock)
        {
            if (!Enabled)
            {
                LogCheckDisabled();
                return PendingCheck;
            }

            if (!PendingCheck.IsCompleted)
                return PendingCheck;

            _pending?.Dispose();
            _pending = new CancellationTokenSource();
            token = _pending.Token;
            // Reserve the shared task before a synchronous cache notification can re-enter CheckAsync.
            start = new TaskCompletionSource<Task>(TaskCreationOptions.RunContinuationsAsynchronously);
            check = start.Task.Unwrap();
            PendingCheck = check;
        }

        start.SetResult(RefreshAsync(token));
        return check;
    }

    private async Task RefreshAsync(CancellationToken cancellationToken)
    {
        UpdateCache? cache = null;
        try
        {
            cache = await _cache.ReadSnapshotAsync();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogCacheReadFailed(ex);
        }

        if (cancellationToken.IsCancellationRequested)
            return;

        var (cached, original) = ReadCurrentManifest(cache);
        var refreshDue = cache is null || IsRefreshDue(cache, cached);
        var allowLinks = !refreshDue && cache is { LastCheckFailed: false };

        await PublishAsync(new CheckResult(cached, allowLinks), cancellationToken);
        if (cancellationToken.IsCancellationRequested)
            return;

        if (!refreshDue)
        {
            if (cache?.LastCheckFailed == true)
            {
                LogRetryDeferred();
            }
            else
            {
                LogCacheCurrent();
            }

            return;
        }

        LogRefreshStarted();
        var refresh = await DownloadManifestAsync(cancellationToken);
        if (cancellationToken.IsCancellationRequested)
        {
            LogRefreshCanceled();
            return;
        }

        if (refresh is { } downloaded)
        {
            LogFeedReceived(downloaded.Manifest.Advisories.Length);
        }
        else
        {
            LogRefreshFailed();
        }

        var accepted = await SaveCheckAsync(original, refresh, cancellationToken);
        if (cancellationToken.IsCancellationRequested)
        {
            LogRefreshCanceled();
            return;
        }

        await PublishAsync(accepted, cancellationToken);
    }

    private (UpdateManifest? Manifest, CacheStamp Original) ReadCurrentManifest(UpdateCache? cache)
    {
        CacheStamp? unsavedAgainst;
        lock (_stateLock)
        {
            unsavedAgainst = _unsavedAgainst;
        }

        // The store can pass the same mutable snapshot to its update delegate.
        var snapshot = cache ?? _cache.Value;
        var original = new CacheStamp(snapshot.ManifestJson, snapshot.LastAttemptUtc, snapshot.LastCheckFailed);
        if (cache is null)
            return (null, unsavedAgainst ?? original);

        if (unsavedAgainst is not { } previous)
            return (ReadCache(cache.ManifestJson), original);

        // Neither an unchanged snapshot nor a failed read supersedes our unsaved download.
        if (!HasInterveningFeed(previous, cache))
            return (null, previous);

        var current = ReadCache(cache.ManifestJson);
        return current is null ? (null, previous) : (current, original);
    }

    private bool IsRefreshDue(UpdateCache cache, UpdateManifest? manifest)
    {
        if (manifest is null && !cache.LastCheckFailed)
            return true;

        if (cache.LastAttemptUtc is not { } lastAttempt)
            return true;

        var interval = cache.LastCheckFailed ? TimeSpan.FromHours(2) : TimeSpan.FromDays(1);
        var age = _clock.GetUtcNow() - lastAttempt;
        return age < TimeSpan.Zero || age >= interval;
    }

    private async Task<(UpdateManifest Manifest, string Json)?> DownloadManifestAsync(CancellationToken cancellationToken)
    {
        try
        {
            // Even the synchronous part of proxy discovery and HTTP setup must stay off the UI thread.
            return await Task.Run(async () =>
            {
                var bytes = await _client.GetByteArrayAsync(ProjectLinks.AdvisoryFeed, cancellationToken);
                var json = new UTF8Encoding(false, true).GetString(bytes);
                return (UpdateManifest.ParseAdvisoryFeed(json, LogInvalidReleases), json);
            }, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException
                                   or IOException or DecoderFallbackException)
        {
            LogCheckFailed(ex);
            return null;
        }
    }

    private async Task<CheckResult> SaveCheckAsync(
        CacheStamp original, (UpdateManifest Manifest, string Json)? refresh, CancellationToken cancellationToken)
    {
        CheckResult? intervening = null;
        try
        {
            await _cache.UpdateSnapshotAsync(state =>
            {
                if (cancellationToken.IsCancellationRequested)
                    return;

                // Another instance may have published a warning or withdrawal while this request was in flight.
                if (HasInterveningFeed(original, state) && ReadCache(state.ManifestJson) is { } current)
                {
                    intervening = new CheckResult(current, !state.LastCheckFailed && !IsRefreshDue(state, current));
                    return;
                }

                state.LastAttemptUtc = _clock.GetUtcNow();
                state.LastCheckFailed = refresh is null;
                if (refresh is { } downloaded)
                {
                    state.ManifestJson = downloaded.Json;
                }
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            LogCacheSaveFailed(ex);
            if (intervening is null && refresh is { } downloaded)
                return new CheckResult(downloaded.Manifest, AllowLinks: true, UnsavedAgainst: original);
        }

        return intervening ?? new CheckResult(refresh?.Manifest, refresh is not null);
    }

    private static bool HasInterveningFeed(CacheStamp original, UpdateCache current)
    {
        if (current.ManifestJson != original.ManifestJson)
            return true;

        // A failed attempt alone should not prevent a concurrent successful refresh.
        if (current.LastCheckFailed)
            return false;

        return original.LastCheckFailed || current.LastAttemptUtc != original.LastAttemptUtc;
    }

    private UpdateManifest? ReadCache(string? json)
    {
        if (json is null)
            return null;

        try
        {
            return UpdateManifest.ParseCached(json, LogInvalidReleases);
        }
        catch (JsonException ex)
        {
            LogCacheInvalid(ex);
            return null;
        }
    }

    private AdvisoryWarning[] Evaluate(UpdateManifest? manifest, bool allowLinks)
    {
        if (manifest is null)
            return [];

        var affected = manifest.Advisories.Where(item => item.Affects(_installed)).ToArray();
        var version = affected.Length > 0 && allowLinks ? manifest.Recommend(_installed) : null;

        if (_logger.IsEnabled(LogLevel.Debug))
        {
            var recommendation = version switch
            {
                not null => version.ToNormalizedString(),
                _ when affected.Length == 0 => "none (no advisories apply)",
                _ when !allowLinks => "none (no current validated feed for links)",
                _ when affected.Any(item => item.HasUnsupportedRequirements) => "none (unsupported advisory requirements)",
                _ => "none (no compatible, unaffected update found)"
            };
            LogAdvisoryEvaluation(_installed.Version.ToNormalizedString(), affected.Length, manifest.Advisories.Length, recommendation);
        }

        if (affected.Length == 0)
            return [];

        var update = version is null ? null : _installed.IsStore
            ? ProjectLinks.StoreListing
            : ProjectLinks.ReleasePage(version);
        return affected.Select(item => new AdvisoryWarning(
            item, allowLinks ? ProjectLinks.AdvisoryDetails(item.DetailsUrl) : null, version, update)).ToArray();
    }

    private Task PublishAsync(CheckResult? result, CancellationToken? refreshToken)
    {
        void Publish()
        {
            lock (_stateLock)
            {
                if (refreshToken is { IsCancellationRequested: true })
                    return;

                // A queued opt-out notification may have been overtaken by a new opt-in.
                if (refreshToken is null && Enabled)
                    return;

                // Only a validated manifest (including an empty one) can replace known risks.
                if (result?.Manifest is { } manifest)
                {
                    _lastValidManifest = manifest;
                    _unsavedAgainst = result.UnsavedAgainst;
                }

                var warnings = Enabled ? Evaluate(_lastValidManifest, result?.AllowLinks == true) : [];
                if (Warnings.SequenceEqual(warnings))
                    return;

                Warnings = warnings;
            }

            WarningsChanged?.Invoke(this, EventArgs.Empty);
        }

        if (_uiTasks is not null && SynchronizationContext.Current != _uiContext)
            return _uiTasks.StartNew(Publish);

        Publish();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_stateLock)
        {
            _pending?.Cancel();
            _pending?.Dispose();
        }

        _client.Dispose();
    }

    private readonly record struct CacheStamp(string? ManifestJson, DateTimeOffset? LastAttemptUtc, bool LastCheckFailed);

    private sealed record CheckResult(UpdateManifest? Manifest, bool AllowLinks, CacheStamp? UnsavedAgainst = null);
}
