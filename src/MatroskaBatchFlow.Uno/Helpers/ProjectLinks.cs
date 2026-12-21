using NuGet.Versioning;

namespace MatroskaBatchFlow.Uno.Helpers;

/// <summary>
/// Web pages about the project that the app opens in the browser.
/// </summary>
public static class ProjectLinks
{
    internal static Uri AdvisoryFeed { get; } = new("https://matroskabatchflow.com/advisories/v1.json");
    internal static Uri StoreListing { get; } = new("https://apps.microsoft.com/detail/9N7D1LQR2WP2");

    internal static Uri ReleasePage(NuGetVersion version) =>
        new($"https://matroskabatchflow.com/releases/{version.ToFullString()}");

    internal static Uri? AdvisoryDetails(string? url)
    {
        const string prefix = "https://matroskabatchflow.com/advisories/";
        if (url is null || !url.StartsWith(prefix, StringComparison.Ordinal))
            return null;

        var slug = url[prefix.Length..];
        if (slug.EndsWith('/'))
        {
            slug = slug[..^1];
        }

        return slug.Length is > 0 and <= 128 && slug.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')
            ? new Uri(url)
            : null;
    }

    /// <summary>
    /// Gets the website page that explains how to support the project.
    /// </summary>
    /// <remarks>
    /// The app links to the website rather than to each donation platform, so the platforms can change without an app update.
    /// </remarks>
    public static Uri SupportPage { get; } = new("https://matroskabatchflow.com/sponsor");
}
