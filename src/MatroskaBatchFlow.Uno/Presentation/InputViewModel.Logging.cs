namespace MatroskaBatchFlow.Uno.Presentation;

/// <summary>
/// LoggerMessage definitions for <see cref="InputViewModel"/>.
/// </summary>
public sealed partial class InputViewModel
{
    [LoggerMessage(Level = LogLevel.Information, Message = "Skipped {ItemCount} dropped item(s) without a file system path")]
    private partial void LogDropItemsWithoutPathSkipped(int itemCount);
}
