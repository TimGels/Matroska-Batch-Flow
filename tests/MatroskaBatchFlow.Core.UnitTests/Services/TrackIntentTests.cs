using MatroskaBatchFlow.Core.Enums;
using MatroskaBatchFlow.Core.Services;
using MatroskaBatchFlow.Core.UnitTests.Builders;

namespace MatroskaBatchFlow.Core.UnitTests.Services;

public class TrackIntentTests
{
    [Fact]
    public void ToString_ForSecondTrack_ReturnsOneBasedLabel()
    {
        var trackInfo = new TrackInfoBuilder().WithType(TrackType.Audio).WithStreamKindID(1).Build();
        var intent = new TrackIntent(trackInfo) { Type = TrackType.Audio, Index = 1 };

        Assert.Equal("Track 2", intent.ToString());
    }
}
