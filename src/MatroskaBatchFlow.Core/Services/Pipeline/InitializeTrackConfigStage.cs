using MatroskaBatchFlow.Core.Enums;
using MatroskaBatchFlow.Core.Models;
using MatroskaBatchFlow.Core.Services.FileProcessing;

namespace MatroskaBatchFlow.Core.Services.Pipeline;

/// <summary>
/// Pipeline stage that adds the track slots of all scanned files in the context, then applies the processing rules
/// once for the whole batch.
/// </summary>
/// <remarks>
/// Reads <see cref="PipelineContextKeys.ScannedFiles"/> from the context. The scanned files must already be in the batch.
/// Reports determinate progress as each file is processed.
/// </remarks>
public sealed class InitializeTrackConfigStage(
    IBatchTrackConfigurationInitializer trackConfigInitializer,
    IFileProcessingEngine fileProcessingRuleEngine,
    IBatchConfiguration batchConfig) : IPipelineStage
{
    /// <inheritdoc />
    public string DisplayName => "Applying track configuration\u2026";

    /// <inheritdoc />
    public bool IsIndeterminate => false;

    /// <inheritdoc />
    public bool ShowsOverlay => true;

    /// <inheritdoc />
    public async Task ExecuteAsync(PipelineContext context, IProgress<(int current, int total)>? progress, CancellationToken ct)
    {
        if (!context.TryGet<List<ScannedFileInfo>>(PipelineContextKeys.ScannedFiles, out var scannedFiles) || scannedFiles.Count == 0)
            return;

        var totalFiles = scannedFiles.Count;

        for (var index = 0; index < totalFiles; index++)
        {
            ct.ThrowIfCancellationRequested();

            trackConfigInitializer.Initialize(scannedFiles[index], TrackType.Audio, TrackType.Video, TrackType.Text);

            progress?.Report((index + 1, totalFiles));

            // Yield to the UI thread's message loop after each file so that progress
            // callbacks and overlay repaints can render between iterations, preventing
            // the UI from freezing during a large batch.
            await Task.Yield();
        }

        // Each rule reads every file in the batch, so one run covers the whole import. Only the batch title comes from
        // the file passed here. An import without supported files leaves the suggested values as they are.
        var lastSupportedFile = scannedFiles.LastOrDefault(file => file.IsSupported);
        if (lastSupportedFile is null)
            return;

        fileProcessingRuleEngine.Apply(lastSupportedFile, batchConfig);
    }
}
