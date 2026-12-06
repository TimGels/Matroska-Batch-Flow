using System.Collections.Immutable;

namespace MatroskaBatchFlow.Core.Models;

/// <summary>
/// Describes the files that can be edited in a batch. Add an entry here to support another extension or container.
/// </summary>
/// <remarks>
/// Code that chooses files before they are scanned, such as a file picker or a folder search, uses
/// <see cref="Extensions"/>. Whether a scanned file is supported is decided by <see cref="ScannedFileInfo.IsSupported"/>.
/// User-facing text inserts these lists instead of naming a format, so adding an entry needs no new strings.
/// </remarks>
public static class SupportedFormat
{
    /// <summary>
    /// Gets the file extensions of supported inputs, including the leading dot.
    /// </summary>
    public static ImmutableList<string> Extensions { get; } = [".mkv"];

    /// <summary>
    /// Gets the container formats that MediaInfo may report for a supported input.
    /// </summary>
    public static ImmutableList<string> Containers { get; } = ["Matroska"];

    /// <summary>
    /// Gets whether a file extension belongs to a supported input. Case is ignored.
    /// </summary>
    /// <param name="extension">The extension including the leading dot, such as <c>.mkv</c>.</param>
    /// <returns><see langword="true"/> if the extension is supported; otherwise, <see langword="false"/>.</returns>
    public static bool IsSupportedExtension(string extension) =>
        Extensions.Contains(extension, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Gets whether a container format reported by MediaInfo belongs to a supported input. Case is ignored.
    /// </summary>
    /// <param name="container">The container format, such as <c>Matroska</c>.</param>
    /// <returns><see langword="true"/> if the container is supported; otherwise, <see langword="false"/>.</returns>
    public static bool IsSupportedContainer(string container) =>
        Containers.Contains(container, StringComparer.OrdinalIgnoreCase);
}
