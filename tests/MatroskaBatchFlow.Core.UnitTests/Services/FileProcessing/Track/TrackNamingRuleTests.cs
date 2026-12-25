using MatroskaBatchFlow.Core.Enums;
using MatroskaBatchFlow.Core.Models;
using MatroskaBatchFlow.Core.Services;
using MatroskaBatchFlow.Core.Services.FileProcessing;
using MatroskaBatchFlow.Core.Services.FileProcessing.Track.Name;
using MatroskaBatchFlow.Core.UnitTests.Builders;
using Microsoft.Extensions.Logging;
using NSubstitute;

namespace MatroskaBatchFlow.Core.UnitTests.Services.FileProcessing.Track;

public class TrackNamingRuleTests
{
    [Theory]
    [InlineData(TrackType.Audio, "")]
    [InlineData(TrackType.Audio, "   ")]
    [InlineData(TrackType.Audio, "Original")]
    [InlineData(TrackType.Video, "")]
    [InlineData(TrackType.Video, "   ")]
    [InlineData(TrackType.Video, "Original")]
    [InlineData(TrackType.Text, "")]
    [InlineData(TrackType.Text, "   ")]
    [InlineData(TrackType.Text, "Original")]
    public void Apply_AfterResettingUserSetName_RestoresDetectedName(TrackType type, string scannedName)
    {
        var trackInfo = new TrackInfoBuilder()
            .WithType(type)
            .WithStreamKindID(0)
            .WithTitle(scannedName)
            .Build();
        var result = new MediaInfoResultBuilder()
            .WithCreatingLibrary()
            .AddMatroskaGeneralTrack()
            .AddTrack(trackInfo)
            .Build();
        var file = new ScannedFileInfo(result, "file.mkv");
        var config = new BatchConfiguration(
            Substitute.For<IScannedFileInfoPathComparer>(),
            Substitute.For<ILogger<BatchConfiguration>>());
        config.FileList.Add(file);
        var intent = new TrackIntent(trackInfo)
        {
            Type = type,
            Index = 0,
            Name = "Edited",
            ShouldModifyName = true
        };
        config.GetTrackListForType(type).Add(intent);
        intent.MarkUserSet(TrackIntentProperty.Name);
        intent.MarkUserSet(TrackIntentProperty.Default);
        var rule = CreateRule(type);

        rule.Apply(file, config);
        Assert.Equal("Edited", intent.Name);

        intent.ResetUserSet(TrackIntentProperty.Name);
        rule.Apply(file, config);

        Assert.Equal(string.IsNullOrWhiteSpace(scannedName) ? string.Empty : scannedName, intent.Name);
        Assert.False(intent.IsNameUserSet);
        Assert.True(intent.IsDefaultUserSet);
        Assert.True(intent.ShouldModifyName);
    }

    [Theory]
    [InlineData(TrackType.Audio)]
    [InlineData(TrackType.Video)]
    [InlineData(TrackType.Text)]
    public void Apply_WhenFirstNameIsLessCommon_SuggestsMostCommonName(TrackType type)
    {
        // Three files have no name, so a blank name would win if it counted.
        var config = CreateBatchConfiguration(type, "Low tone", "Japanese", "Japanese", "", "", "");

        CreateRule(type).Apply(config.FileList[0], config);

        Assert.Equal("Japanese", config.GetTrackListForType(type)[0].Name);
    }

    [Theory]
    [InlineData(TrackType.Audio)]
    [InlineData(TrackType.Video)]
    [InlineData(TrackType.Text)]
    public void Apply_WhenNamesAreEquallyCommon_SuggestsFirstNameInFileOrder(TrackType type)
    {
        var config = CreateBatchConfiguration(type, "Low tone", "Japanese", "Japanese", "Low tone");

        CreateRule(type).Apply(config.FileList[0], config);

        Assert.Equal("Low tone", config.GetTrackListForType(type)[0].Name);
    }

    private static IFileProcessingRule CreateRule(TrackType type)
    {
        return type switch
        {
            TrackType.Audio => new AudioTrackNamingRule(),
            TrackType.Video => new VideoTrackNamingRule(),
            TrackType.Text => new SubtitleTrackNamingRule(),
            _ => throw new ArgumentOutOfRangeException(nameof(type))
        };
    }

    private static BatchConfiguration CreateBatchConfiguration(TrackType type, params string[] namesInFileOrder)
    {
        var config = new BatchConfiguration(
            Substitute.For<IScannedFileInfoPathComparer>(),
            Substitute.For<ILogger<BatchConfiguration>>());

        for (int i = 0; i < namesInFileOrder.Length; i++)
        {
            var result = new MediaInfoResultBuilder()
                .WithCreatingLibrary()
                .AddMatroskaGeneralTrack()
                .AddTrack(new TrackInfoBuilder()
                    .WithType(type)
                    .WithStreamKindID(0)
                    .WithTitle(namesInFileOrder[i])
                    .Build())
                .Build();
            config.FileList.Add(new ScannedFileInfo(result, $"file{i + 1}.mkv"));
        }

        var trackInfo = config.FileList[0].GetTracks(type)[0];
        config.GetTrackListForType(type).Add(new TrackIntent(trackInfo) { Type = type, Index = 0 });

        return config;
    }
}
