using CommunityToolkit.Mvvm.Messaging;
using MatroskaBatchFlow.Core.Models;
using MatroskaBatchFlow.Core.Services;
using MatroskaBatchFlow.Core.Services.Pipeline;
using MatroskaBatchFlow.Uno.Messages;
using MatroskaBatchFlow.Uno.Services.Pipeline;
using Microsoft.Extensions.Logging;
using NSubstitute;

namespace MatroskaBatchFlow.Uno.UnitTests.Services.Pipeline;

/// <summary>
/// Contains unit tests for the <see cref="FindFilesInFoldersStage"/> class.
/// </summary>
/// <remarks>
/// These tests search real folders and compare paths the way the current platform does, so CI also runs them on Linux
/// and macOS.
/// </remarks>
[Collection(MessengerCollectionDefinition.Name)]
[Trait("Category", "PlatformSpecific")]
public sealed class FindFilesInFoldersStageTests : IDisposable
{
    private readonly string _root = Directory.CreateDirectory(
        Path.Combine(Path.GetTempPath(), "FindFilesInFoldersStageTests", Guid.NewGuid().ToString("N"))).FullName;

    private readonly UserSettings _settings = new();
    private readonly FindFilesInFoldersStage _stage;

    public FindFilesInFoldersStageTests()
    {
        var userSettings = Substitute.For<IWritableSettings<UserSettings>>();
        userSettings.Value.Returns(_settings);

        var platformService = Substitute.For<IPlatformService>();
        platformService.IsWindows().Returns(OperatingSystem.IsWindows());

        _stage = new FindFilesInFoldersStage(
            userSettings,
            platformService,
            Substitute.For<ILogger<FindFilesInFoldersStage>>());
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public async Task ExecuteAsync_AddsFolderFilesAfterDroppedFiles_OnceEach()
    {
        _settings.Input.IncludeSubfolders = true;
        var looseFile = CreateFile("loose.mkv");
        var droppedTwice = CreateFile(Path.Combine("Show", "episode 1.mkv"));
        var episode2 = CreateFile(Path.Combine("Show", "episode 2.mkv"));
        var nested = CreateFile(Path.Combine("Show", "Season 2", "episode 3.mkv"));
        CreateFile(Path.Combine("Show", "cover.jpg"));
        var context = CreateContext(
            [new FileInfo(looseFile), new FileInfo(droppedTwice)],
            [new DirectoryInfo(Path.Combine(_root, "Show")), new DirectoryInfo(Path.Combine(_root, "Show", "Season 2"))]);

        await _stage.ExecuteAsync(context, null, CancellationToken.None);

        Assert.False(context.IsAborted);
        Assert.Equal(
            [looseFile, droppedTwice, episode2, nested],
            context.Get<FileInfo[]>(PipelineContextKeys.InputFiles).Select(file => file.FullName));
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 2)]
    public async Task ExecuteAsync_SearchesSubfolders_OnlyWhenTheSettingIsOn(bool includeSubfolders, int expectedCount)
    {
        _settings.Input.IncludeSubfolders = includeSubfolders;
        CreateFile(Path.Combine("Show", "episode 1.mkv"));
        CreateFile(Path.Combine("Show", "Season 2", "episode 2.mkv"));
        var context = CreateContext([], [new DirectoryInfo(Path.Combine(_root, "Show"))]);

        await _stage.ExecuteAsync(context, null, CancellationToken.None);

        Assert.Equal(expectedCount, context.Get<FileInfo[]>(PipelineContextKeys.InputFiles).Length);
    }

    [Fact]
    public async Task ExecuteAsync_SkipsHiddenFilesInADroppedFolder()
    {
        var episode = CreateFile(Path.Combine("Show", "episode 1.mkv"));
        var hidden = CreateFile(Path.Combine("Show", ".episode 2.mkv"));
        // Linux and macOS treat names that start with a dot as hidden. Windows needs the attribute.
        if (OperatingSystem.IsWindows())
        {
            File.SetAttributes(hidden, File.GetAttributes(hidden) | FileAttributes.Hidden);
        }
        var context = CreateContext([], [new DirectoryInfo(Path.Combine(_root, "Show"))]);

        await _stage.ExecuteAsync(context, null, CancellationToken.None);

        Assert.Equal([episode], context.Get<FileInfo[]>(PipelineContextKeys.InputFiles).Select(file => file.FullName));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExecuteAsync_WhenTheFoldersHaveNoFilesToAdd_ReportsThemAndAborts(bool includeSubfolders)
    {
        _settings.Input.IncludeSubfolders = includeSubfolders;
        CreateFile(Path.Combine("Empty", "notes.txt"));
        var context = CreateContext(
            [],
            [new DirectoryInfo(Path.Combine(_root, "Empty")), new DirectoryInfo(Path.Combine(_root, "Missing"))]);

        var messages = await ExecuteAndCollectMessagesAsync(context);

        Assert.True(context.IsAborted);
        Assert.Equal([new NoFilesInFoldersMessage(2, includeSubfolders)], messages);
    }

    [Fact]
    public async Task ExecuteAsync_WhenTheFoldersHaveNoFilesToAdd_StillImportsTheDroppedFiles()
    {
        var droppedFile = CreateFile("loose.mkv");
        Directory.CreateDirectory(Path.Combine(_root, "Empty"));
        var context = CreateContext([new FileInfo(droppedFile)], [new DirectoryInfo(Path.Combine(_root, "Empty"))]);

        var messages = await ExecuteAndCollectMessagesAsync(context);

        Assert.False(context.IsAborted);
        Assert.Empty(messages);
        Assert.Equal([droppedFile], context.Get<FileInfo[]>(PipelineContextKeys.InputFiles).Select(file => file.FullName));
    }

    private async Task<List<NoFilesInFoldersMessage>> ExecuteAndCollectMessagesAsync(PipelineContext context)
    {
        var messages = new List<NoFilesInFoldersMessage>();
        var recipient = new object();
        WeakReferenceMessenger.Default.Register<NoFilesInFoldersMessage>(recipient, (_, message) => messages.Add(message));

        try
        {
            await _stage.ExecuteAsync(context, null, CancellationToken.None);
        }
        finally
        {
            WeakReferenceMessenger.Default.UnregisterAll(recipient);
        }

        return messages;
    }

    private static PipelineContext CreateContext(FileInfo[] files, DirectoryInfo[] folders)
    {
        var context = new PipelineContext();
        context.Set(PipelineContextKeys.InputFiles, files);
        context.Set(PipelineContextKeys.InputFolders, folders);
        return context;
    }

    private string CreateFile(string relativePath)
    {
        var path = Path.Combine(_root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "dummy");
        return path;
    }
}
