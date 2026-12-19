namespace MatroskaBatchFlow.Uno.Utilities;

public static partial class AppEnvironmentHelper
{
    [LoggerMessage(Level = LogLevel.Warning, Message = "Cannot read Installation.json. The installation method is unknown.")]
    private static partial void LogInstallationUnknown(ILogger logger, Exception ex);
}
