using System.Runtime.InteropServices;
using MatroskaBatchFlow.Core.Builders.MkvPropeditArguments;
using MatroskaBatchFlow.Core.Enums;
using MatroskaBatchFlow.Core.Models;
using MatroskaBatchFlow.Core.Models.AppSettings;
using MatroskaBatchFlow.Core.Services;
using MatroskaBatchFlow.Core.Services.Processing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace MatroskaBatchFlow.Uno.IntegrationTests;

[Collection("Integration")]
public class BundledMediaInfoCompatibilityTests
{
    private static IntPtr _bundledMediaInfoLibraryHandle;

    // Both fixtures hold the same metadata; the FFmpeg and mkvmerge versions differ in header layout.
    public static TheoryData<string> FixtureFileNames =>
    [
        "BundledBinaryCompatibility.Ffmpeg.mkv",
        "BundledBinaryCompatibility.Mkvmerge.mkv"
    ];

    public static bool IsWindowsOrLinux => OperatingSystem.IsWindows() || OperatingSystem.IsLinux();

    [Theory(Skip = "The repository bundles MediaInfo only for Windows and Linux.", SkipUnless = nameof(IsWindowsOrLinux))]
    [MemberData(nameof(FixtureFileNames))]
    public async Task BundledMediaInfo_ScansKnownMatroskaFixture(string fixtureFileName)
    {
        var binariesDirectory = Path.Combine(AppContext.BaseDirectory, "Binaries");
        var libraryFileName = OperatingSystem.IsWindows() ? "MediaInfo.dll" : "libmediainfo.so";
        var mediaInfoPath = Path.Combine(binariesDirectory, libraryFileName);
        Assert.True(File.Exists(mediaInfoPath), $"Bundled MediaInfo library was not found at '{mediaInfoPath}'.");

        var fixturePath = GetFixturePath(fixtureFileName);
        var scanner = CreateScanner();
        var scannedFile = Assert.Single(await scanner.ScanAsync([new FileInfo(fixturePath)]));

        Assert.True(scannedFile.IsSupported);
        Assert.Equal((1, 2, 2), (scannedFile.VideoTrackCount, scannedFile.AudioTrackCount, scannedFile.SubtitleTrackCount));
        var general = Assert.Single(scannedFile.Result.Media.Track, track => track.Type == TrackType.General);
        Assert.Equal("Matroska", general.Format);
        Assert.Equal("Fixture title", general.Title);
        Assert.Equal([(0, "Black video", "en", true, false)], TrackMetadataFor(scannedFile, TrackType.Video));
        Assert.Equal(
            [(0, "Low tone", "en", true, false), (1, "High tone", "ja", false, false)],
            TrackMetadataFor(scannedFile, TrackType.Audio));
        Assert.Equal(
            [(0, "First caption", "en", false, false), (1, "Second caption", "fr", true, true)],
            TrackMetadataFor(scannedFile, TrackType.Text));
        Assert.False(string.IsNullOrWhiteSpace(scannedFile.Result.CreatingLibrary.Version));
    }

    internal static (int StreamKindId, string Title, string Language, bool Default, bool Forced)[] TrackMetadataFor(
        ScannedFileInfo file, TrackType trackType) =>
        [.. file.GetTracks(trackType).Select(track => (track.StreamKindID, track.Title, track.Language, track.Default, track.Forced))];

    internal static string GetFixturePath(string fixtureFileName)
    {
        var fixturePath = Path.Combine(AppContext.BaseDirectory, "Fixtures", fixtureFileName);
        Assert.True(File.Exists(fixturePath), $"Compatibility fixture was not found at '{fixturePath}'.");
        return fixturePath;
    }

    internal static FileScanner CreateScanner()
    {
        if (_bundledMediaInfoLibraryHandle == IntPtr.Zero)
        {
            var libraryFileName = OperatingSystem.IsWindows()
                ? "MediaInfo.dll"
                : OperatingSystem.IsLinux()
                    ? "libmediainfo.so"
                    : throw new PlatformNotSupportedException("The repository bundles MediaInfo only for Windows and Linux.");
            var libraryPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "Binaries", libraryFileName));
            _bundledMediaInfoLibraryHandle = NativeLibrary.Load(libraryPath);
        }

        var optionsMonitor = Substitute.For<IOptionsMonitor<ScanOptions>>();
        optionsMonitor.CurrentValue.Returns(new ScanOptions());

        return new FileScanner(
            optionsMonitor,
            Substitute.For<ILogger<FileScanner>>());
    }
}

[Collection("Integration")]
public class BundledMkvPropeditCompatibilityTests
{
    public static bool IsWindows => OperatingSystem.IsWindows();

    [Theory(Skip = "The repository bundles only the Windows mkvpropedit executable.", SkipUnless = nameof(IsWindows))]
    [MemberData(nameof(BundledMediaInfoCompatibilityTests.FixtureFileNames), MemberType = typeof(BundledMediaInfoCompatibilityTests))]
    public async Task BundledMkvPropedit_EditsMetadataAndMediaInfoReadsChanges(string fixtureFileName)
    {
        var binariesDirectory = Path.Combine(AppContext.BaseDirectory, "Binaries");
        var mkvPropeditPath = Path.Combine(binariesDirectory, "mkvpropedit.exe");
        Assert.True(File.Exists(mkvPropeditPath), $"Bundled mkvpropedit was not found at '{mkvPropeditPath}'.");

        var temporaryDirectory = Directory.CreateTempSubdirectory("MatroskaBatchFlow-compatibility-");
        try
        {
            var mediaPath = Path.Combine(temporaryDirectory.FullName, "Compatibility ü file.mkv");
            File.Copy(BundledMediaInfoCompatibilityTests.GetFixturePath(fixtureFileName), mediaPath);

            var scanner = BundledMediaInfoCompatibilityTests.CreateScanner();
            var initialScan = Assert.Single(await scanner.ScanAsync([new FileInfo(mediaPath)]));
            Assert.True(initialScan.IsSupported);
            Assert.Equal((1, 2, 2), (initialScan.VideoTrackCount, initialScan.AudioTrackCount, initialScan.SubtitleTrackCount));
            var initialVideo = Assert.Single(BundledMediaInfoCompatibilityTests.TrackMetadataFor(initialScan, TrackType.Video));
            var initialAudio = BundledMediaInfoCompatibilityTests.TrackMetadataFor(initialScan, TrackType.Audio);
            var initialSubtitles = BundledMediaInfoCompatibilityTests.TrackMetadataFor(initialScan, TrackType.Text);

            // The quotes and the trailing backslash also check that text reaches mkvpropedit unchanged.
            const string expectedTitle = "CI \"compatibility title\" Ω";
            const string expectedVideoName = "CI video track";
            const string expectedAudioName = "CI second audio\\";
            const string expectedSubtitleName = "CI second subtitle";
            var arguments = new MkvPropeditArgumentsBuilder()
                .SetInputFile(mediaPath)
                .WithTitle(expectedTitle)
                .AddTrack(track => track
                    .SetTrackType(TrackType.Video)
                    .SetTrackId(1)
                    .WithName(expectedVideoName))
                .AddTrack(track => track
                    .SetTrackType(TrackType.Audio)
                    .SetTrackId(2)
                    .WithName(expectedAudioName)
                    .WithLanguage("deu")
                    .WithIsDefault(true))
                .AddTrack(track => track
                    .SetTrackType(TrackType.Text)
                    .SetTrackId(2)
                    .WithName(expectedSubtitleName)
                    .WithLanguage("spa")
                    .WithIsForced(false))
                .Build();

            var settings = Substitute.For<IWritableSettings<UserSettings>>();
            settings.Value.Returns(new UserSettings());
            var executor = new MkvPropeditExecutor(
                Options.Create(new AppConfigOptions
                {
                    Environment = "IntegrationTest",
                    MkvPropeditPath = mkvPropeditPath,
                    UserSettingsPath = "UserSettings.json"
                }),
                settings,
                new ProcessRunner(Substitute.For<ILogger<ProcessRunner>>()),
                Substitute.For<ILogger<MkvPropeditExecutor>>());

            var editResult = await executor.ExecuteAsync(
                string.Join(" ", arguments),
                ct: TestContext.Current.CancellationToken);

            Assert.True(editResult.Status == MkvPropeditStatus.Success,
                $"mkvpropedit returned {editResult.Status}.{Environment.NewLine}{editResult.StandardOutput}{Environment.NewLine}{editResult.StandardError}");
            Assert.Equal(
                Path.GetFullPath(mkvPropeditPath),
                Path.GetFullPath(editResult.ResolvedExecutablePath),
                StringComparer.OrdinalIgnoreCase);

            var editedScan = Assert.Single(await scanner.ScanAsync([new FileInfo(mediaPath)]));
            Assert.Equal(expectedTitle, editedScan.Result.Media.Track.Single(track => track.Type == TrackType.General).Title);
            Assert.Equal(
                [initialVideo with { Title = expectedVideoName }],
                BundledMediaInfoCompatibilityTests.TrackMetadataFor(editedScan, TrackType.Video));
            Assert.Equal(
                [initialAudio[0], initialAudio[1] with { Title = expectedAudioName, Language = "de", Default = true }],
                BundledMediaInfoCompatibilityTests.TrackMetadataFor(editedScan, TrackType.Audio));
            Assert.Equal(
                [initialSubtitles[0], initialSubtitles[1] with { Title = expectedSubtitleName, Language = "es", Forced = false }],
                BundledMediaInfoCompatibilityTests.TrackMetadataFor(editedScan, TrackType.Text));
        }
        finally
        {
            temporaryDirectory.Delete(recursive: true);
        }
    }
}
