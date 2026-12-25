using System.Collections.Immutable;
using MatroskaBatchFlow.Core.Enums;
using MatroskaBatchFlow.Core.Models;
using MatroskaBatchFlow.Core.Services;
using MatroskaBatchFlow.Core.Services.FileProcessing;
using MatroskaBatchFlow.Core.Services.FileProcessing.Track;
using MatroskaBatchFlow.Core.Services.FileProcessing.Track.Name;
using MatroskaBatchFlow.Core.Services.Pipeline;
using MatroskaBatchFlow.Core.UnitTests.Builders;
using Microsoft.Extensions.Logging;
using NSubstitute;

namespace MatroskaBatchFlow.Core.UnitTests.Services.Pipeline;

public class RefreshTrackDefaultsStageTests
{
    private static readonly MatroskaLanguageOption _english = new("English", "en", "eng", "eng", "eng");
    private static readonly MatroskaLanguageOption _japanese = new("Japanese", "ja", "jpn", "jpn", "jpn");

    private readonly BatchConfiguration _batchConfig;
    private readonly BatchTrackConfigurationInitializer _initializer;
    private readonly RefreshTrackDefaultsStage _stage;

    public RefreshTrackDefaultsStageTests()
    {
        var platformService = Substitute.For<IPlatformService>();
        platformService.IsWindows().Returns(true);
        _batchConfig = new BatchConfiguration(
            new ScannedFileInfoPathComparer(platformService), Substitute.For<ILogger<BatchConfiguration>>());

        var languageProvider = Substitute.For<ILanguageProvider>();
        languageProvider.Languages.Returns(ImmutableList.Create(_english, _japanese));
        languageProvider.Resolve("eng").Returns(_english);
        languageProvider.Resolve("jpn").Returns(_japanese);
        _initializer = new BatchTrackConfigurationInitializer(_batchConfig, new TrackIntentFactory(languageProvider));

        var engine = new FileProcessingEngine(
            [new AudioTrackNamingRule(), new TrackLanguageRule(languageProvider), new TrackDefaultRule(), new TrackForcedRule(), new FileTitleNamingRule()]);
        _stage = new RefreshTrackDefaultsStage(engine, _batchConfig);
    }

    [Fact]
    public async Task ExecuteAsync_AfterFilesAreRemoved_SuggestsValuesFromRemainingFiles()
    {
        // Arrange
        var first = CreateScannedFile("a.mkv", "Movie A", "jpn", "Japanese", isDefault: true, isForced: true);
        var second = CreateScannedFile("b.mkv", "Movie B", "jpn", "Japanese", isDefault: true, isForced: true);
        var third = CreateScannedFile("c.mkv", "Movie C", "eng", "English", isDefault: false, isForced: false);
        await AddFilesAsync(third, first, second);
        var track = Assert.Single(_batchConfig.AudioTracks);
        Assert.Equal(("Movie B", _japanese, true, true), (_batchConfig.Title, track.Language, track.Default, track.Forced));

        // Act
        _batchConfig.FileList.RemoveRange([first, second]);
        await _stage.ExecuteAsync(new PipelineContext(), progress: null, CancellationToken.None);

        // Assert
        Assert.Equal(("Movie C", "English", _english, false, false),
            (_batchConfig.Title, track.Name, track.Language, track.Default, track.Forced));
    }

    [Fact]
    public async Task ExecuteAsync_AfterFilesAreRemoved_KeepsEditedAndSwitchedOnValues()
    {
        // Arrange
        var first = CreateScannedFile("a.mkv", "Movie A", "jpn", "Japanese", isDefault: true, isForced: true);
        var second = CreateScannedFile("b.mkv", "Movie B", "jpn", "Japanese", isDefault: true, isForced: true);
        var third = CreateScannedFile("c.mkv", "Movie C", "eng", "English", isDefault: false, isForced: false);
        await AddFilesAsync(third, first, second);
        var track = Assert.Single(_batchConfig.AudioTracks);
        track.Name = "Dialogue";
        track.MarkUserSet(TrackIntentProperty.Name);
        track.ShouldModifyDefaultFlag = true;
        _batchConfig.ShouldModifyTitle = true;

        // Act
        _batchConfig.FileList.RemoveRange([first, second]);
        await _stage.ExecuteAsync(new PipelineContext(), progress: null, CancellationToken.None);

        // Assert
        Assert.Equal(("Movie B", "Dialogue", true), (_batchConfig.Title, track.Name, track.Default));
        Assert.Equal((_english, false), (track.Language, track.Forced));
    }

    [Fact]
    public async Task ExecuteAsync_NoSupportedFilesLeft_KeepsValues()
    {
        // Arrange
        var supported = CreateScannedFile("a.mkv", "Movie A", "jpn", "Japanese", isDefault: true, isForced: false);
        await AddFilesAsync(supported, CreateScannedFile("clip.mp4", "Clip", "eng", "English", isDefault: false, isForced: false));

        // Act
        _batchConfig.FileList.Remove(supported);
        await _stage.ExecuteAsync(new PipelineContext(), progress: null, CancellationToken.None);

        // Assert
        Assert.Equal("Movie A", _batchConfig.Title);
        Assert.Same(_japanese, Assert.Single(_batchConfig.AudioTracks).Language);
    }

    private async Task AddFilesAsync(params ScannedFileInfo[] files)
    {
        _batchConfig.FileList.AddRange(files);
        foreach (var file in files)
        {
            _initializer.Initialize(file, TrackType.Audio);
        }

        await _stage.ExecuteAsync(new PipelineContext(), progress: null, CancellationToken.None);
    }

    private static ScannedFileInfo CreateScannedFile(string path, string title, string language, string trackName, bool isDefault, bool isForced)
    {
        var result = new MediaInfoResultBuilder()
            .WithCreatingLibrary()
            .AddTrack(new TrackInfoBuilder().WithType(TrackType.General).WithFormat("Matroska").WithTitle(title).Build())
            .AddTrack(new TrackInfoBuilder()
                .WithType(TrackType.Audio)
                .WithStreamKindID(0)
                .WithTitle(trackName)
                .WithLanguage(language)
                .WithDefault(isDefault)
                .WithForced(isForced)
                .Build())
            .Build();

        return new ScannedFileInfo(result, path);
    }
}
