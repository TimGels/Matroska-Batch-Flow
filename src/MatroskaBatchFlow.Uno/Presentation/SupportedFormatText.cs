namespace MatroskaBatchFlow.Uno.Presentation;

/// <summary>
/// Lists the supported extensions and containers for localized phrases.
/// </summary>
/// <remarks>
/// The values themselves are not translated. They are joined with the localized <c>SupportedFormatListSeparator</c>, so
/// adding a format to <see cref="SupportedFormat"/> needs no new strings. Phrases that read differently for one or
/// several values pick their string with <see cref="UiText.CountedKey"/> and the number of values.
/// </remarks>
public static class SupportedFormatText
{
    /// <summary>
    /// Gets the supported extensions as a localized list, for example ".mkv" or ".mkv, .mka".
    /// </summary>
    public static string Extensions => Join(SupportedFormat.Extensions);

    /// <summary>
    /// Gets the supported containers as a localized list, for example "Matroska" or "Matroska, WebM".
    /// </summary>
    public static string Containers => Join(SupportedFormat.Containers);

    private static string Join(IEnumerable<string> values) => string.Join(UiText.Get("SupportedFormatListSeparator"), values);
}
