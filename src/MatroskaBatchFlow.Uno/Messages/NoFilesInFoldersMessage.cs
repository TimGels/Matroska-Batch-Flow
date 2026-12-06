namespace MatroskaBatchFlow.Uno.Messages;

/// <summary>
/// Reports that the dropped folders contain no files that can be added to the batch.
/// </summary>
/// <param name="FolderCount">The number of dropped folders.</param>
/// <param name="IncludedSubfolders">Whether the subfolders of the dropped folders were searched as well.</param>
public sealed record NoFilesInFoldersMessage(int FolderCount, bool IncludedSubfolders);
