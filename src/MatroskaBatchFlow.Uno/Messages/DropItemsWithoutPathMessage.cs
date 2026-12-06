namespace MatroskaBatchFlow.Uno.Messages;

/// <summary>
/// Reports that dropped items were skipped because they have no file system path, such as a folder on a phone or camera
/// connected over USB. Items on a network share have a path and are not affected.
/// </summary>
/// <param name="ItemCount">The number of skipped items.</param>
public sealed record DropItemsWithoutPathMessage(int ItemCount);
