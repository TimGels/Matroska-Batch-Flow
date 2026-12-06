namespace MatroskaBatchFlow.Uno.Behavior;

/// <summary>
/// Receives the items dropped on an element that uses <see cref="DropFilesBehavior"/>.
/// </summary>
public interface IFilesDropped
{
    /// <summary>
    /// Handles the dropped items.
    /// </summary>
    /// <param name="files">The dropped files and folders.</param>
    /// <returns>A <see cref="Task"/> that completes when the items have been handled.</returns>
    Task OnFilesDroppedAsync(IStorageItem[] files);
}
