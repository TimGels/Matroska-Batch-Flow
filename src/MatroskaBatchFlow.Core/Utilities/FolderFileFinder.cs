namespace MatroskaBatchFlow.Core.Utilities;

/// <summary>
/// Finds the files in a folder that have one of the allowed extensions.
/// </summary>
public static class FolderFileFinder
{
    /// <summary>
    /// Gets the order in which found files are added: by path ignoring case, then by exact path. Names that differ only in
    /// case, which case-sensitive file systems allow, therefore keep the same order whatever order they are found in.
    /// </summary>
    public static IComparer<string> PathOrder { get; } = Comparer<string>.Create((first, second) =>
    {
        var result = StringComparer.OrdinalIgnoreCase.Compare(first, second);
        return result != 0 ? result : StringComparer.Ordinal.Compare(first, second);
    });

    /// <summary>
    /// Finds the files in a folder whose extension is allowed, optionally including its subfolders.
    /// </summary>
    /// <remarks>
    /// Subfolders that cannot be read are skipped. System files and folders inside <paramref name="folderPath"/> are
    /// always skipped, so searching a whole drive does not add deleted files from its Recycle Bin. The folder itself is
    /// searched even when it has the System attribute, because drive roots such as <c>C:\</c> have it too.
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
