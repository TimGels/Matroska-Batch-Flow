using MatroskaBatchFlow.Core.Enums;
using MatroskaBatchFlow.Core.Models;
using MatroskaBatchFlow.Core.Services;
using MatroskaBatchFlow.Core.Services.FileProcessing;
using MatroskaBatchFlow.Core.Services.Pipeline;
using MatroskaBatchFlow.Core.UnitTests.Builders;
using Microsoft.Extensions.Logging;
using NSubstitute;

namespace MatroskaBatchFlow.Core.UnitTests.Services.Pipeline;

public class InitializeTrackConfigStageTests
{
    private readonly BatchConfiguration _batchConfig;
    private readonly IFileProcessingEngine _engine = Substitute.For<IFileProcessingEngine>();
    private readonly InitializeTrackConfigStage _stage;

    public InitializeTrackConfigStageTests()
    {
        var platformService = Substitute.For<IPlatformService>();
        platformService.IsWindows().Returns(true);
        _batchConfig = new BatchConfiguration(
            new ScannedFileInfoPathComparer(platformService), Substitute.For<ILogger<BatchConfiguration>>());

        var languageProvider = Substitute.For<ILanguageProvider>();
        languageProvider.Resolve(Arg.Any<string?>()).Returns(MatroskaLanguageOption.Undetermined);
        _stage = new InitializeTrackConfigStage(
            new BatchTrackConfigurationInitializer(_batchConfig, new TrackIntentFactory(languageProvider)), _engine, _batchConfig);
    }

    [Fact]
    public async Task ExecuteAsync_SeveralFiles_RunsRulesOnceWithLastSupportedFileAfterAllSlotsExist()
    {
        // Arrange
        var lastSupportedFile = CreateScannedFile("episode-02.mkv", audioTrackCount: 2);
        List<int> slotCounts = [];
        _engine.When(engine => engine.Apply(lastSupportedFile, _batchConfig))
            .Do(_ => slotCounts.Add(_batchConfig.AudioTracks.Count));

        // Act
        await ImportAsync(CreateScannedFile("episode-01.mkv", audioTrackCount: 1), lastSupportedFile, CreateScannedFile("clip.mp4", audioTrackCount: 3));

        // Assert
        _engine.ReceivedWithAnyArgs(1).Apply(default!, default!);
        Assert.Equal([2], slotCounts);
    }

    [Fact]
    public async Task ExecuteAsync_ImportWithoutSupportedFiles_DoesNotRunRules()
    {
        _batchConfig.FileList.Add(CreateScannedFile("existing.mkv", audioTrackCount: 1));

        await ImportAsync(CreateScannedFile("clip.mp4", audioTrackCount: 1));

        _engine.DidNotReceiveWithAnyArgs().Apply(default!, default!);
    }

    private async Task ImportAsync(params ScannedFileInfo[] files)
    {
        // The stage runs after the scanned files have been added to the batch.
        _batchConfig.FileList.AddRange(files);
        var context = new PipelineContext();
        context.Set(PipelineContextKeys.ScannedFiles, files.ToList());

        await _stage.ExecuteAsync(context, progress: null, CancellationToken.None);
    }

    private static ScannedFileInfo CreateScannedFile(string path, int audioTrackCount)
    {
        var builder = new MediaInfoResultBuilder().WithCreatingLibrary().AddMatroskaGeneralTrack();
        for (var i = 0; i < audioTrackCount; i++)
        {
            builder.AddTrackOfType(TrackType.Audio, i);
        }

        return new ScannedFileInfo(builder.Build(), path);
    }
}
