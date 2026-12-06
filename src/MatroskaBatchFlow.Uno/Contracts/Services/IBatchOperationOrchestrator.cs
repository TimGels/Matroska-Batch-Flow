namespace MatroskaBatchFlow.Uno.Contracts.Services;

/// <summary>
/// Orchestrates batch-mutating file operations (import, remove, revalidate)
/// and manages overlay feedback state throughout each pipeline.
/// </summary>
public interface IBatchOperationOrchestrator
{
    /// <summary>
    /// Imports files by scanning them with MediaInfo, refreshing stale metadata,
    /// initializing track configurations, and adding them to the batch.
    /// Duplicate files are filtered and reported to the user.
    /// </summary>
    /// <param name="files">The files to import into the current batch.</param>
    Task ImportFilesAsync(FileInfo[] files);

    /// <summary>
    /// Imports files like <see cref="ImportFilesAsync(FileInfo[])"/>, together with the supported files found in folders.
    /// </summary>
    /// <remarks>
    /// Subfolders are searched only when <see cref="UserSettings.InputSettings.IncludeSubfolders"/> is on. If the folders
    /// contain no supported files and no files are given, the user is told and nothing is imported.
    /// </remarks>
    /// <param name="files">The files to import into the current batch.</param>
    /// <param name="folders">The folders whose files are imported as well.</param>
    Task ImportFilesAsync(FileInfo[] files, DirectoryInfo[] folders);

    /// <summary>
    /// Removes the specified files from the current batch.
    /// </summary>
    /// <param name="files">The scanned file info objects to remove.</param>
    Task RemoveFilesAsync(IEnumerable<ScannedFileInfo> files);

    /// <summary>
    /// Forces a re-validation of the current batch against current validation settings.
    /// </summary>
    Task RevalidateAsync();
}
