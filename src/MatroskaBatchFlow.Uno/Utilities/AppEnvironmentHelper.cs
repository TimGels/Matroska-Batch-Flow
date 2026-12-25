using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using NuGet.Versioning;

namespace MatroskaBatchFlow.Uno.Utilities;

/// <summary>
/// Provides helper methods for checking the application's runtime environment.
/// </summary>
public static partial class AppEnvironmentHelper
{
    // Cache the result to avoid repeated exception handling, which is costly.
    private static readonly Lazy<bool> _isPackagedApp = new(DetectIsPackagedApp);
    private static readonly JsonSerializerOptions MarkerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        AllowDuplicateProperties = false
    };

    private sealed record InstallationMarker(string? Distribution, string? Installation);

    /// <summary>
    /// Determines whether the current application is running as a packaged app.
    /// </summary>
    /// <returns><see langword="true"/> if the application is running as a packaged app; otherwise, <see langword="false"/>.</returns>
    public static bool IsPackagedApp() => _isPackagedApp.Value;

    /// <summary>
    /// Identifies this copy using the running binary and its own package, never another installation's registration.
    /// </summary>
    /// <param name="logger">Reports unreadable or invalid packaging metadata.</param>
    /// <returns>The build and installation to use for local advisory and release matching.</returns>
    public static ReleaseTarget GetReleaseTarget(ILogger logger)
    {
        var version = GetApplicationVersion();
        var release = new ReleaseTarget(
            GetSemanticApplicationVersion(version),
            OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsLinux() ? "linux" : "unknown",
            RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant(),
            PlatformInfo.IsSkia ? "skia" : PlatformInfo.IsWinAppSDK ? "winappsdk" : "unknown",
            "direct");

#if WINDOWS10_0_19041_0_OR_GREATER
        if (IsPackagedApp())
        {
            return release with
            {
                Distribution = Package.Current.SignatureKind == PackageSignatureKind.Store ? "microsoftStore" : "direct",
                Installation = "msix"
            };
        }
#endif
        var markerPath = Path.Combine(AppContext.BaseDirectory, "Installation.json");
        return release with { Installation = ReadInstallationMethod(markerPath, logger) };
    }

    /// <summary>
    /// Reads the installation method recorded alongside an unpackaged build.
    /// </summary>
    /// <param name="markerPath">Path to the installation marker.</param>
    /// <param name="logger">Reports unreadable or invalid markers.</param>
    /// <returns>The direct installation method, or <see langword="null"/> if unknown.</returns>
    public static string? ReadInstallationMethod(string markerPath, ILogger logger)
    {
        try
        {
            var marker = JsonSerializer.Deserialize<InstallationMarker>(File.ReadAllText(markerPath), MarkerOptions);
            if (marker?.Distribution != "direct")
                throw new JsonException("Expected a direct distribution marker.");

            if (marker.Installation is not ("installer" or "standalone" or "appImage" or "deb"))
                throw new JsonException("Invalid direct installation method.");

            return marker.Installation;
        }
        catch (FileNotFoundException)
        {
            // Local builds have no package marker.
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            LogInstallationUnknown(logger, ex);
            return null;
        }
    }

    /// <summary>
    /// Gets the application version.
    /// </summary>
    /// <returns>The application <see cref="Version"/>, or a default version (0.0.0) if unavailable.</returns>
    public static Version GetApplicationVersion()
    {
        if (IsPackagedApp())
        {
#if WINDOWS10_0_19041_0_OR_GREATER
            var pkgVersion = Windows.ApplicationModel.Package.Current.Id.Version;
            return new Version(pkgVersion.Major, pkgVersion.Minor, pkgVersion.Build, pkgVersion.Revision);
#endif
        }

        return Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0, 0);
    }

    internal static NuGetVersion GetSemanticApplicationVersion(Version? fallback = null)
    {
        var informationalVersion = Assembly.GetExecutingAssembly()
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        return GetSemanticApplicationVersion(informationalVersion, fallback);
    }

    internal static NuGetVersion GetSemanticApplicationVersion(string? informationalVersion, Version? fallback)
    {
        if (NuGetVersion.TryParse(informationalVersion, out var version) && !version.IsLegacyVersion)
        {
            return version;
        }

        var applicationVersion = fallback ?? GetApplicationVersion();
        return new NuGetVersion(applicationVersion.Major, applicationVersion.Minor, Math.Max(applicationVersion.Build, 0));
    }

    /// <summary>
    /// Gets the application version shown to users, without build metadata such as the commit hash.
    /// </summary>
    /// <returns>The version with its prerelease label, for example <c>0.17.0-beta.1</c>.</returns>
    internal static string GetDisplayVersion() => GetSemanticApplicationVersion().ToNormalizedString();

    internal static string GetDisplayVersion(string? informationalVersion, Version? fallback) =>
        GetSemanticApplicationVersion(informationalVersion, fallback).ToNormalizedString();

    private static bool DetectIsPackagedApp()
    {
#if WINDOWS10_0_19041_0_OR_GREATER
        try
        {
            var x = Assembly.GetEntryAssembly()?.GetName().Name;
            // This will throw an exception if the app is not packaged.
            _ = Package.Current.Id.Name;
            return true;
        }
        catch
        {
            return false;
        }
#else
        return false;
#endif
    }
}
