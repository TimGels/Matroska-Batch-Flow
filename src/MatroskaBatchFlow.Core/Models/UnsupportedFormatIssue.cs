namespace MatroskaBatchFlow.Core.Models;

/// <summary>
/// Identifies why a scanned file cannot be edited in a batch.
/// </summary>
public enum UnsupportedFormatKind
{
    /// <summary>
    /// The file name has no extension.
    /// </summary>
    MissingExtension,

    /// <summary>
    /// The file extension is not one of the <see cref="SupportedFormat.Extensions"/>. <see cref="UnsupportedFormatIssue.Detail"/> holds the extension.
    /// </summary>
    WrongExtension,

    /// <summary>
    /// The scan could not identify the container format.
    /// </summary>
    UnknownContainer,

    /// <summary>
    /// The container is not one of the <see cref="SupportedFormat.Containers"/>. <see cref="UnsupportedFormatIssue.Detail"/> holds the detected container.
    /// </summary>
    WrongContainer
}

/// <summary>
/// File eligibility evidence. The diagnostic is for logs; clients can localize the kind and its scanned detail.
/// </summary>
/// <param name="Kind">Why the file is unsupported.</param>
/// <param name="Detail">The scanned extension or container for <see cref="UnsupportedFormatKind.WrongExtension"/> and <see cref="UnsupportedFormatKind.WrongContainer"/>; otherwise, null.</param>
public sealed record UnsupportedFormatIssue(UnsupportedFormatKind Kind, string? Detail = null)
{
    /// <summary>
    /// Gets an English description of the issue, used for logs and the validation result message.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><see cref="Kind"/> is not a defined value.</exception>
    public string Diagnostic => Kind switch
    {
        UnsupportedFormatKind.MissingExtension => $"Missing file extension. Expected {ListOf(SupportedFormat.Extensions)}.",
        UnsupportedFormatKind.WrongExtension => $"Unsupported extension: {Detail}. Expected {ListOf(SupportedFormat.Extensions)}.",
        UnsupportedFormatKind.UnknownContainer => "The scan could not identify the container format.",
        UnsupportedFormatKind.WrongContainer => $"Detected container: {Detail}. Expected {ListOf(SupportedFormat.Containers)}.",
        _ => throw new ArgumentOutOfRangeException(nameof(Kind))
    };

    /// <summary>
    /// Joins values into an English list, such as ".mkv", ".mkv or .mka" or ".mkv, .mka or .mks".
    /// </summary>
    /// <param name="values">The values to list.</param>
    /// <returns>The values separated by commas, with "or" before the last one.</returns>
    private static string ListOf(IReadOnlyList<string> values) => values.Count <= 1
        ? string.Concat(values)
        : $"{string.Join(", ", values.Take(values.Count - 1))} or {values[^1]}";
}
