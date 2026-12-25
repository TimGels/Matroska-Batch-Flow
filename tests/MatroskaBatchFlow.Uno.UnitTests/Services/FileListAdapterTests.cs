using MatroskaBatchFlow.Core.Models;
using MatroskaBatchFlow.Core.Services;
using MatroskaBatchFlow.Core.UnitTests.Builders;
using MatroskaBatchFlow.Uno.Services;
using Microsoft.Extensions.Logging;
using NSubstitute;

namespace MatroskaBatchFlow.Uno.UnitTests.Services;

public class FileListAdapterTests
{
    [Fact]
    public void FileReplacedInBatch_KeepsRowPosition()
    {
        // Arrange
        var platformService = Substitute.For<IPlatformService>();
        platformService.IsWindows().Returns(true);
        var batchConfig = new BatchConfiguration(
            new ScannedFileInfoPathComparer(platformService), Substitute.For<ILogger<BatchConfiguration>>());
        using var adapter = new FileListAdapter(batchConfig, Substitute.For<ILogger<FileListAdapter>>());
        var otherFile = CreateScannedFile("episode-02.mkv");
        var freshScan = CreateScannedFile("episode-01.mkv");
        adapter.AddFiles([CreateScannedFile("episode-01.mkv"), otherFile]);

        // Act
        batchConfig.FileList[0] = freshScan;

        // Assert
        Assert.Equal([freshScan, otherFile], batchConfig.FileList);
        Assert.Equal([freshScan, otherFile], adapter.ScannedFileViewModels.Select(row => row.FileInfo));
    }

    private static ScannedFileInfo CreateScannedFile(string path) =>
        new(new MediaInfoResultBuilder().WithCreatingLibrary().AddMatroskaGeneralTrack().Build(), path);
}
