using CommunityToolkit.Mvvm.Messaging;
using MatroskaBatchFlow.Core.Services;
using MatroskaBatchFlow.Core.Services.Pipeline;
using MatroskaBatchFlow.Core.Utilities;
using MatroskaBatchFlow.Uno.Messages;

namespace MatroskaBatchFlow.Uno.Services.Pipeline;

/// <summary>
/// Pipeline stage that adds the files in dropped folders to the files to import.
/// Reads <see cref="PipelineContextKeys.InputFolders"/> and extends <see cref="PipelineContextKeys.InputFiles"/>.
/// </summary>
/// <remarks>
/// Only files with one of the <see cref="SupportedFormat.Extensions"/> are added, so a folder never adds a file that the
/// checks reject for its extension. Hidden files and folders inside a dropped folder are skipped, as Explorer hides them
/// by default. That also keeps out the Recycle Bin and dot folders such as a Linux trash folder. Folders with only the
/// System attribute, such as folders with a custom icon, are searched. Subfolders are searched only when
/// <see cref="UserSettings.InputSettings.IncludeSubfolders"/> is on. A file that was also dropped by itself, or that is
/// found through more than one dropped folder, is added once. If the drop leaves nothing to import, the stage sends a
/// <see cref="NoFilesInFoldersMessage"/> and aborts the pipeline.
/// </remarks>
public sealed partial class FindFilesInFoldersStage(
    IWritableSettings<UserSettings> userSettings,
    IPlatformService platformService,
    ILogger<FindFilesInFoldersStage> logger) : IPipelineStage
{
    /// <inheritdoc />
    public string DisplayName => "Finding files in folders\u2026";

    /// <inheritdoc />
    public bool IsIndeterminate => true;

    /// <inheritdoc />
    public bool ShowsOverlay => true;

    /// <inheritdoc />
    public async Task ExecuteAsync(PipelineContext context, IProgress<(int current, int total)>? progress, CancellationToken ct)
    {
        if (!context.TryGet<DirectoryInfo[]>(PipelineContextKeys.InputFolders, out var folders) || folders.Length == 0)
            return;

        var droppedFiles = context.TryGet<FileInfo[]>(PipelineContextKeys.InputFiles, out var files) ? files : [];
        var includeSubfolders = userSettings.Value.Input?.IncludeSubfolders == true;

        var foundPaths = await Task.Run(() => FindFiles(folders, includeSubfolders, ct), ct);

        var comparer = platformService.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var knownPaths = new HashSet<string>(droppedFiles.Select(file => file.FullName), comparer);
        var addedFiles = foundPaths.Where(knownPaths.Add).Select(path => new FileInfo(path)).ToList();
        LogFilesFound(addedFiles.Count, folders.Length, includeSubfolders);

        if (droppedFiles.Length == 0 && addedFiles.Count == 0)
        {
            WeakReferenceMessenger.Default.Send(new NoFilesInFoldersMessage(folders.Length, includeSubfolders));
            context.IsAborted = true;
            return;
        }

        FileInfo[] inputFiles = [.. droppedFiles, .. addedFiles];
        context.Set(PipelineContextKeys.InputFiles, inputFiles);
    }

    /// <summary>
    /// Finds the supported files in each folder, sorted by path within each folder so the order does not depend on the file system.
    /// </summary>
    /// <param name="folders">The folders to search, in the order they were dropped.</param>
    /// <param name="includeSubfolders">Whether to search the subfolders as well.</param>
    /// <param name="ct">The token that cancels the search between folders.</param>
    /// <returns>The paths of the files found. A folder that cannot be searched contributes none.</returns>
    private List<string> FindFiles(DirectoryInfo[] folders, bool includeSubfolders, CancellationToken ct)
    {
        var paths = new List<string>();

        foreach (var folder in folders)
        {
            ct.ThrowIfCancellationRequested();

            try
            {
                var folderPaths = FolderFileFinder
                    .FindFiles(folder.FullName, SupportedFormat.Extensions, includeSubfolders, excludeHidden: true)
                    .ToList();
                folderPaths.Sort(FolderFileFinder.PathOrder);
                paths.AddRange(folderPaths);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                LogFolderSearchFailed(folder.FullName, ex);
            }
        }

        return paths;
    }
}
