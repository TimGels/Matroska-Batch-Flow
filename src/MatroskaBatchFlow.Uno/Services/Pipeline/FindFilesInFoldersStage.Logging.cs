namespace MatroskaBatchFlow.Uno.Services.Pipeline;

/// <summary>
/// LoggerMessage definitions for <see cref="FindFilesInFoldersStage"/>.
/// </summary>
public sealed partial class FindFilesInFoldersStage
{
    [LoggerMessage(Level = LogLevel.Debug, Message = "Found {FileCount} file(s) to add in {FolderCount} dropped folder(s). Subfolders included: {IncludeSubfolders}")]
    private partial void LogFilesFound(int fileCount, int folderCount, bool includeSubfolders);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not search the dropped folder {FolderPath}")]
    private partial void LogFolderSearchFailed(string folderPath, Exception ex);
}
