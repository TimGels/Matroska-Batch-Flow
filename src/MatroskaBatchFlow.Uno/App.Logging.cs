using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.InteropServices;
using MatroskaBatchFlow.Uno.Utilities;

namespace MatroskaBatchFlow.Uno;

/// <summary>
/// LoggerMessage definitions for <see cref="App"/>.
/// </summary>
public partial class App
{
    [LoggerMessage(Level = LogLevel.Information, Message = "Application started")]
    private static partial void LogApplicationStarted(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "  Version: {Version}")]
    private static partial void LogStartupVersion(ILogger logger, string version);

    [LoggerMessage(Level = LogLevel.Information, Message = "  Platform: {Platform}")]
    private static partial void LogStartupPlatform(ILogger logger, string platform);

    [LoggerMessage(Level = LogLevel.Information, Message = "  OS: {OperatingSystem}")]
    private static partial void LogStartupOS(ILogger logger, string operatingSystem);

    [LoggerMessage(Level = LogLevel.Information, Message = "  Runtime: {Runtime}")]
    private static partial void LogStartupRuntime(ILogger logger, string runtime);

    [LoggerMessage(Level = LogLevel.Information, Message = "  Architecture: {Architecture}")]
    private static partial void LogStartupArchitecture(ILogger logger, string architecture);

    [LoggerMessage(Level = LogLevel.Information, Message = "  Build: {BuildConfiguration}")]
    private static partial void LogStartupBuild(ILogger logger, string buildConfiguration);

    [LoggerMessage(Level = LogLevel.Information, Message = "  Culture: {Culture}")]
    private static partial void LogStartupCulture(ILogger logger, string culture);

    [LoggerMessage(Level = LogLevel.Critical, Message = "Unhandled exception occurred: {Message}")]
    private static partial void LogUnhandledException(ILogger logger, Exception ex, string message);

    [LoggerMessage(Level = LogLevel.Error, Message = "Failed to install the Skia Win32 drag-and-drop workaround.")]
    private static partial void LogSkiaWin32DragDropWorkaroundFailed(ILogger logger, Exception exception);

    /// <summary>
    /// Logs application startup information including version, platform, and environment details.
    /// </summary>
    [SuppressMessage("Performance", "CA1873:Avoid potentially expensive logging", Justification = "Logging startup info is important for diagnostics and only occurs during application launch.")]
    private static void LogStartupInfo(ILogger logger)
    {
        LogApplicationStarted(logger);
        // Includes build metadata such as the commit hash, which the UI hides.
        LogStartupVersion(logger, AppEnvironmentHelper.GetSemanticApplicationVersion().ToFullString());
        LogStartupPlatform(logger, GetPlatformType());
        LogStartupOS(logger, RuntimeInformation.OSDescription);
        LogStartupRuntime(logger, RuntimeInformation.FrameworkDescription);
        LogStartupArchitecture(logger, RuntimeInformation.ProcessArchitecture.ToString());
        LogStartupBuild(logger, GetBuildConfiguration());
        LogStartupCulture(logger, CultureInfo.CurrentUICulture.Name);
    }

    /// <summary>
    /// Determines the platform type based on compile-time constants.
    /// </summary>
    private static string GetPlatformType()
    {
#if WINDOWS10_0_19041_0_OR_GREATER
        return AppEnvironmentHelper.IsPackagedApp()
            ? "WinAppSDK (Packaged)"
            : "WinAppSDK (Unpackaged)";
#elif HAS_UNO_SKIA
        return "Skia Desktop";
#else
        return "Unknown";
#endif
    }

    /// <summary>
    /// Gets the build configuration (Debug or Release).
    /// </summary>
    private static string GetBuildConfiguration()
    {
#if DEBUG
        return "Debug";
#else
        return "Release";
#endif
    }
}
