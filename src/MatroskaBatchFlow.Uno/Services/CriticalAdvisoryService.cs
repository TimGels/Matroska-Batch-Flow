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
public sealed partial class CriticalAdvisoryService : ICriticalAdvisoryService, IDisposable
{
    private readonly IWritableSettings<UserSettings> _settings;
    private readonly ISnapshotStore<UpdateCache> _cache;
    private readonly ReleaseTarget _installed;
    private readonly HttpClient _client;
    private readonly TimeProvider _clock;
    private readonly ILogger<CriticalAdvisoryService> _logger;
    private readonly SynchronizationContext? _uiContext = SynchronizationContext.Current;
    private readonly TaskFactory? _uiTasks;
    private CancellationTokenSource? _pending;

    /// <summary>
    /// Initializes the checker on the UI thread so warning changes return to its synchronization context.
    /// </summary>
    /// <param name="settings">User preferences.</param>
    /// <param name="cache">Shared website manifest cache.</param>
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
        if (_uiContext is not null)
        {
            _uiTasks = new TaskFactory(TaskScheduler.FromCurrentSynchronizationContext());
        }

        _client = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(5),
            MaxResponseContentBufferSize = 256 * 1024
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
    public async Task SetEnabledAsync(bool enabled)
    {
        Enabled = enabled;
        if (!enabled)
        {
            _pending?.Cancel();
            PendingCheck = Task.CompletedTask;
            await PublishAsync([]);
        }
        else
        {
            _ = CheckAsync();
        }

        await _settings.UpdateAsync(settings => settings.UI.CheckForCriticalAdvisories = enabled);
    }

    /// <inheritdoc />
    public Task CheckAsync()
    {
        if (!Enabled || !PendingCheck.IsCompleted)
            return PendingCheck;

        _pending?.Dispose();
        _pending = new CancellationTokenSource();
        PendingCheck = RefreshAsync(_pending.Token);
        return PendingCheck;
    }

    private async Task RefreshAsync(CancellationToken cancellationToken)
    {
        var cache = _cache.Value;
        var cached = ReadCache(cache.ManifestJson);
        var interval = cache.LastCheckFailed ? TimeSpan.FromHours(2) : TimeSpan.FromDays(1);
        var age = _clock.GetUtcNow() - cache.LastAttemptUtc;
        var withinInterval = age >= TimeSpan.Zero && age < interval;
        var refreshDue = !withinInterval || (cached is null && !cache.LastCheckFailed);

        // Stale risks still need acknowledgement, but don't advertise a fix until it is confirmed.
        var cachedWarnings = Evaluate(cached, allowLinks: !refreshDue && !cache.LastCheckFailed);
        await PublishAsync(cachedWarnings, cancellationToken);
        if (!refreshDue || cancellationToken.IsCancellationRequested)
            return;

        var refresh = await DownloadManifestAsync(cancellationToken);
        if (cancellationToken.IsCancellationRequested)
            return;

        if (refresh is not null)
        {
            await PublishAsync(Evaluate(refresh.Value.Manifest, allowLinks: true), cancellationToken);
            if (cancellationToken.IsCancellationRequested)
                return;
        }

        await SaveCheckAsync(refresh?.Json);
        if (refresh is not null || cancellationToken.IsCancellationRequested)
            return;

        // A different instance may have refreshed or withdrawn the warnings while we were offline.
        var latestJson = _cache.Value.ManifestJson;
        if (latestJson != cache.ManifestJson)
        {
            await PublishAsync(Evaluate(ReadCache(latestJson), allowLinks: false), cancellationToken);
        }
    }

    private async Task<(UpdateManifest Manifest, string Json)?> DownloadManifestAsync(CancellationToken cancellationToken)
    {
        try
        {
            // Even the synchronous part of proxy discovery and HTTP setup must stay off the UI thread.
            return await Task.Run(async () =>
            {
                var bytes = await _client.GetByteArrayAsync(ProjectLinks.UpdateManifest, cancellationToken);
                var json = new UTF8Encoding(false, true).GetString(bytes);
                return (UpdateManifest.Parse(json), json);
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

    private async Task SaveCheckAsync(string? validatedJson)
    {
        try
        {
            await _cache.UpdateSnapshotAsync(state =>
            {
                state.LastAttemptUtc = _clock.GetUtcNow();
                state.LastCheckFailed = validatedJson is null;
                if (validatedJson is not null)
                {
                    state.ManifestJson = validatedJson;
                }
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            LogCacheSaveFailed(ex);
        }
    }

    private UpdateManifest? ReadCache(string? json)
    {
        if (json is null)
            return null;

        try
        {
            return UpdateManifest.Parse(json);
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
        if (affected.Length == 0)
            return [];

        var version = allowLinks ? manifest.Recommend(_installed) : null;
        var update = version is null ? null : _installed.IsStore
            ? ProjectLinks.StoreListing
            : ProjectLinks.ReleasePage(version);
        return affected.Select(item => new AdvisoryWarning(
            item, allowLinks ? ProjectLinks.AdvisoryDetails(item.DetailsUrl) : null, version, update)).ToArray();
    }

    private Task PublishAsync(IReadOnlyList<AdvisoryWarning> warnings, CancellationToken cancellationToken = default)
    {
        void Publish()
        {
            // Opting out can cancel a refresh while its notification is waiting on the UI thread.
            if (cancellationToken.IsCancellationRequested)
                return;

            if (Warnings.SequenceEqual(warnings))
                return;

            Warnings = warnings;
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
        _pending?.Cancel();
        _pending?.Dispose();
        _client.Dispose();
    }
}
