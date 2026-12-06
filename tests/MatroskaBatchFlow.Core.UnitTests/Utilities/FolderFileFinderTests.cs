using System.Security.AccessControl;
using System.Security.Principal;
using MatroskaBatchFlow.Core.Utilities;

namespace MatroskaBatchFlow.Core.UnitTests.Utilities;

/// <summary>
/// Contains unit tests for the <see cref="FolderFileFinder"/> class.
/// </summary>
public sealed class FolderFileFinderTests : IDisposable
{
    private static readonly string[] MkvOnly = [".mkv"];

    private readonly string _root = Directory.CreateDirectory(
        Path.Combine(Path.GetTempPath(), "FolderFileFinderTests", Guid.NewGuid().ToString("N"))).FullName;

    public static bool IsWindows => OperatingSystem.IsWindows();

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FindFiles_SearchesSubfolders_OnlyWhenIncluded(bool includeSubfolders)
    {
        var top = CreateFile("episode 1.mkv");
        var nested = CreateFile(Path.Combine("Season 1", "Extras", "episode 2.mkv"));

        var found = FolderFileFinder.FindFiles(_root, MkvOnly, includeSubfolders, excludeHidden: false);

        string[] expected = includeSubfolders ? [top, nested] : [top];
        Assert.Equal(expected.Order(), found.Order());
    }

    [Fact]
    public void FindFiles_MatchesExtensions_IgnoringCase()
    {
        var lower = CreateFile("lower.mkv");
        var upper = CreateFile("UPPER.MKV");
        CreateFile("video.mp4");
        CreateFile("notes.txt");

        var found = FolderFileFinder.FindFiles(_root, MkvOnly, includeSubfolders: false, excludeHidden: false);

        Assert.Equal(new[] { lower, upper }.Order(), found.Order());
    }

    [Fact]
    public void FindFiles_SkipsSubfoldersThatCannotBeRead()
    {
        var readable = CreateFile(Path.Combine("Readable", "episode 1.mkv"));
        CreateFile(Path.Combine("Locked", "episode 2.mkv"));
        var locked = new DirectoryInfo(Path.Combine(_root, "Locked"));

        DenyListing(locked);
        try
        {
            if (CanList(locked))
                Assert.Skip("The current user can list every folder, for example because it runs as root.");

            var found = FolderFileFinder.FindFiles(_root, MkvOnly, includeSubfolders: true, excludeHidden: false);

            Assert.Equal(new[] { readable }, found);
        }
        finally
        {
            AllowListing(locked);
        }
    }

    [Fact(Skip = "Only Windows has a System attribute.", SkipUnless = nameof(IsWindows))]
    public void FindFiles_SkipsSystemFolders_SoARecycleBinIsNotSearched()
    {
        var kept = CreateFile("episode 1.mkv");
        CreateFile(Path.Combine("$RECYCLE.BIN", "$R123456.mkv"));
        var recycleBin = new DirectoryInfo(Path.Combine(_root, "$RECYCLE.BIN"));
        recycleBin.Attributes |= FileAttributes.System;

        try
        {
            var found = FolderFileFinder.FindFiles(_root, MkvOnly, includeSubfolders: true, excludeHidden: false);

            Assert.Equal(new[] { kept }, found);
        }
        finally
        {
            recycleBin.Attributes &= ~FileAttributes.System;
        }
    }

    [Fact(Skip = "Only Windows has a System attribute.", SkipUnless = nameof(IsWindows))]
    public void FindFiles_SearchesTheFolderItself_EvenWithTheSystemAttribute_LikeADriveRoot()
    {
        var episode = CreateFile("episode 1.mkv");
        var root = new DirectoryInfo(_root);
        root.Attributes |= FileAttributes.System;

        try
        {
            var found = FolderFileFinder.FindFiles(_root, MkvOnly, includeSubfolders: false, excludeHidden: false);

            Assert.Equal(new[] { episode }, found);
        }
        finally
        {
            root.Attributes &= ~FileAttributes.System;
        }
    }

    [Theory]
    [InlineData("episode.mkv", "EPISODE.mkv")]
    [InlineData("EPISODE.mkv", "episode.mkv")]
    public void PathOrder_SortsNamesThatDifferOnlyInCase_TheSameWayInAnyOrder(string foundFirst, string foundSecond)
    {
        List<string> paths = ["b.mkv", foundFirst, "A.mkv", foundSecond];

        paths.Sort(FolderFileFinder.PathOrder);

        Assert.Equal(["A.mkv", "b.mkv", "EPISODE.mkv", "episode.mkv"], paths);
    }

    private string CreateFile(string relativePath)
    {
        var path = Path.Combine(_root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "dummy");
        return path;
    }

    private static bool CanList(DirectoryInfo folder)
    {
        try
        {
            _ = folder.EnumerateFileSystemInfos().ToList();
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static void DenyListing(DirectoryInfo folder)
    {
        if (OperatingSystem.IsWindows())
        {
            var security = folder.GetAccessControl();
            security.AddAccessRule(CreateListDenyRule());
            folder.SetAccessControl(security);
        }
        else
        {
            folder.UnixFileMode = UnixFileMode.None;
        }
    }

    private static void AllowListing(DirectoryInfo folder)
    {
        if (OperatingSystem.IsWindows())
        {
            var security = folder.GetAccessControl();
            security.RemoveAccessRule(CreateListDenyRule());
            folder.SetAccessControl(security);
        }
        else
        {
            folder.UnixFileMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static FileSystemAccessRule CreateListDenyRule() => new(
        WindowsIdentity.GetCurrent().User!,
        FileSystemRights.ListDirectory,
        AccessControlType.Deny);
}
