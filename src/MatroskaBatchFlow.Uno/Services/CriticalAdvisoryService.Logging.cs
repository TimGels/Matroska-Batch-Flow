namespace MatroskaBatchFlow.Uno.Services;

public sealed partial class CriticalAdvisoryService
{
    [LoggerMessage(Level = LogLevel.Information, Message = "Critical advisory check skipped: checks are disabled.")]
    private partial void LogCheckDisabled();

    [LoggerMessage(Level = LogLevel.Information, Message = "Critical advisory refresh skipped: the cached feed is still current.")]
    private partial void LogCacheCurrent();

    [LoggerMessage(Level = LogLevel.Information, Message = "Critical advisory refresh skipped: waiting to retry after a previous failure.")]
    private partial void LogRetryDeferred();

    [LoggerMessage(Level = LogLevel.Information, Message = "Checking for critical advisories.")]
    private partial void LogRefreshStarted();

    [LoggerMessage(Level = LogLevel.Information, Message = "Critical advisory feed received with {AdvisoryCount} advisories.")]
    private partial void LogFeedReceived(int advisoryCount);

    [LoggerMessage(Level = LogLevel.Information, Message = "Critical advisory refresh canceled.")]
    private partial void LogRefreshCanceled();

    [LoggerMessage(Level = LogLevel.Information, Message = "Critical advisory refresh failed. Keeping any previously validated warnings.")]
    private partial void LogRefreshFailed();

    [LoggerMessage(Level = LogLevel.Debug, Message = "Critical advisory refresh failure details.")]
    private partial void LogCheckFailed(Exception ex);

    [LoggerMessage(Level = LogLevel.Debug,
        Message = "Critical advisory evaluation for {InstalledVersion}: {AffectedCount} of {AdvisoryCount} advisories apply. Update recommendation: {Recommendation}.")]
    private partial void LogAdvisoryEvaluation(string installedVersion, int affectedCount, int advisoryCount, string recommendation);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not reload the critical advisory cache. Retaining known warnings.")]
    private partial void LogCacheReadFailed(Exception ex);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not save the critical advisory cache.")]
    private partial void LogCacheSaveFailed(Exception ex);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Invalid advisory release candidates. Showing warnings without update recommendations.")]
    private partial void LogInvalidReleases(Exception ex);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Ignoring an invalid cached advisory feed.")]
    private partial void LogCacheInvalid(Exception ex);
}
