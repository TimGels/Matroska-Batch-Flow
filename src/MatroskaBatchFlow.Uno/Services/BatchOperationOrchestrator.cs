using MatroskaBatchFlow.Core.Services.Pipeline;
using MatroskaBatchFlow.Uno.Contracts.Services;
using MatroskaBatchFlow.Uno.Services.Pipeline;

namespace MatroskaBatchFlow.Uno.Services;

/// <summary>
/// Orchestrates batch-mutating file operations by composing pipeline stages
/// and delegating execution to <see cref="IPipelineRunner"/>.
/// </summary>
/// <param name="runner">The pipeline runner that executes stages sequentially.</param>
/// <param name="findFilesInFoldersStage">Stage: adds the files found in dropped folders to the input set.</param>
/// <param name="filterDuplicatesStage">Stage: filters duplicate files from the input set.</param>
/// <param name="scanFilesStage">Stage: scans files with MediaInfo.</param>
/// <param name="refreshStaleMetadataStage">Stage: refreshes metadata for stale files.</param>
/// <param name="initTrackConfigStage">Stage: initializes track configurations and applies processing rules.</param>
/// <param name="addFilesStage">Stage: adds scanned files to the batch.</param>
/// <param name="removeFilesStage">Stage: removes files from the batch.</param>
/// <param name="refreshTrackDefaultsStage">Stage: updates the suggested values after files are removed.</param>
/// <param name="validateStage">Stage: triggers revalidation.</param>
/// <param name="logger">The logger for recording orchestration operations.</param>
public sealed partial class BatchOperationOrchestrator(
    IPipelineRunner runner,
    FindFilesInFoldersStage findFilesInFoldersStage,
    FilterDuplicateFilesStage filterDuplicatesStage,
    ScanFilesStage scanFilesStage,
    RefreshStaleMetadataStage refreshStaleMetadataStage,
    InitializeTrackConfigStage initTrackConfigStage,
    AddFilesToBatchStage addFilesStage,
    RemoveFilesFromBatchStage removeFilesStage,
    RefreshTrackDefaultsStage refreshTrackDefaultsStage,
    ValidateStage validateStage,
    ILogger<BatchOperationOrchestrator> logger) : IBatchOperationOrchestrator
{
    /// <inheritdoc />
    public Task ImportFilesAsync(FileInfo[] files) => ImportFilesAsync(files, []);

    /// <inheritdoc />
    public async Task ImportFilesAsync(FileInfo[] files, DirectoryInfo[] folders)
    {
        files ??= [];
        folders ??= [];
        if (files.Length == 0 && folders.Length == 0)
            return;

        LogImportingFiles(files.Length, folders.Length);

        var context = new PipelineContext();
        context.Set(PipelineContextKeys.InputFiles, files);

        List<IPipelineStage> stages =
        [
            filterDuplicatesStage,
            scanFilesStage,
            refreshStaleMetadataStage,
            addFilesStage,
            initTrackConfigStage,
            validateStage
        ];

        if (folders.Length > 0)
        {
            // Only folder drops get this stage, so importing files alone does not briefly show its overlay.
            context.Set(PipelineContextKeys.InputFolders, folders);
            stages.Insert(0, findFilesInFoldersStage);
        }

        await runner.RunAsync(stages, context);
    }

    /// <inheritdoc />
    public async Task RemoveFilesAsync(IEnumerable<ScannedFileInfo> files)
    {
        var filesToRemove = files.ToList();
        if (filesToRemove.Count == 0)
            return;

        var context = new PipelineContext();
        context.Set(PipelineContextKeys.FilesToRemove, filesToRemove);

        await runner.RunAsync(
        [
            removeFilesStage,
            refreshTrackDefaultsStage,
            validateStage
        ], context);
    }

    /// <inheritdoc />
    public async Task RevalidateAsync()
    {
        var context = new PipelineContext();

        await runner.RunAsync(
        [
            validateStage
        ], context);
    }
}
