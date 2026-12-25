using MatroskaBatchFlow.Core.Services.FileProcessing;

namespace MatroskaBatchFlow.Core.Services.Pipeline;

/// <summary>
/// Pipeline stage that updates the suggested track values and batch title from the files that are left in the batch.
/// </summary>
/// <remarks>
/// Values the user has edited or whose change is switched on are kept. Nothing changes when no supported file is left.
/// </remarks>
/// <param name="fileProcessingEngine">The engine that derives the suggested values from the batch.</param>
/// <param name="batchConfig">The batch configuration to update.</param>
public sealed class RefreshTrackDefaultsStage(
    IFileProcessingEngine fileProcessingEngine,
    IBatchConfiguration batchConfig) : IPipelineStage
{
    /// <inheritdoc />
    public string DisplayName => "Updating track defaults\u2026";

    /// <inheritdoc />
    public bool IsIndeterminate => true;

    /// <inheritdoc />
    public bool ShowsOverlay => false;

    /// <inheritdoc />
    public Task ExecuteAsync(PipelineContext context, IProgress<(int current, int total)>? progress, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        var lastSupportedFile = batchConfig.FileList.LastOrDefault(file => file.IsSupported);
        if (lastSupportedFile is null)
            return Task.CompletedTask;

        // Each rule reads every file in the batch, so one run is enough. Only the batch title comes from the file
        // passed here, and an import takes it from the last supported file too.
        fileProcessingEngine.Apply(lastSupportedFile, batchConfig);

        return Task.CompletedTask;
    }
}
