namespace MatroskaBatchFlow.Core.Utilities;

/// <summary>
/// Finds the files in a folder that have one of the allowed extensions.
/// </summary>
public static class FolderFileFinder
{
    /// <summary>
    /// Finds the files in a folder whose extension is allowed, optionally including its subfolders.
    /// </summary>
    /// <remarks>
    /// Subfolders that cannot be read are skipped. System files and folders are always skipped, so searching a whole
    /// drive does not add deleted files from its Recycle Bin.
    /// </remarks>
    /// <param name="folderPath">The folder to search.</param>
    /// <param name="allowedExtensions">The extensions to include, such as <c>.mkv</c>. Case is ignored.</param>
    /// <param name="includeSubfolders">Whether to search the subfolders as well.</param>
    /// <param name="excludeHidden">Whether to skip hidden files and folders.</param>
    /// <returns>The full paths of the matching files. The folder is searched while the result is enumerated.</returns>
    /// <exception cref="ArgumentException"><paramref name="folderPath"/> is empty or consists only of white space.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="folderPath"/> or <paramref name="allowedExtensions"/> is <see langword="null"/>.</exception>
    /// <exception cref="DirectoryNotFoundException">The folder does not exist.</exception>
    public static IEnumerable<string> FindFiles(
        string folderPath,
        IEnumerable<string> allowedExtensions,
        bool includeSubfolders,
        bool excludeHidden)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folderPath);
        ArgumentNullException.ThrowIfNull(allowedExtensions);

        var extensions = new HashSet<string>(allowedExtensions, StringComparer.OrdinalIgnoreCase);
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = includeSubfolders,
            IgnoreInaccessible = true,
            // The default skips hidden entries too, which would ignore excludeHidden.
            AttributesToSkip = excludeHidden ? FileAttributes.System | FileAttributes.Hidden : FileAttributes.System,
        };

        return Directory.EnumerateFiles(folderPath, "*", options)
            .Where(path => extensions.Contains(Path.GetExtension(path)));
    }
}
