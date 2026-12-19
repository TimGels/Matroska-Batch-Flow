namespace MatroskaBatchFlow.Uno.Services;

public sealed partial class CriticalAdvisoryService
{
    [LoggerMessage(Level = LogLevel.Debug, Message = "Advisory check failed. Retaining previously validated warnings.")]
    private partial void LogCheckFailed(Exception ex);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not reload the critical advisory cache. Retaining known warnings.")]
    private partial void LogCacheReadFailed(Exception ex);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not save the critical advisory cache.")]
    private partial void LogCacheSaveFailed(Exception ex);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Invalid advisory release candidates. Showing warnings without update recommendations.")]
    private partial void LogInvalidReleases(Exception ex);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Ignoring an invalid cached advisory feed.")]
    private partial void LogCacheInvalid(Exception ex);
}
