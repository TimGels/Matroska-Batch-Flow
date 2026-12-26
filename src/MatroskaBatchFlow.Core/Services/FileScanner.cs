using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using MatroskaBatchFlow.Core.Converters.JsonConverters;
using MatroskaBatchFlow.Core.Models;
using MatroskaBatchFlow.Core.Models.AppSettings;
using MatroskaBatchFlow.Core.Utilities;
using MatroskaBatchFlow.Core.Utilities.MediaInfoLib;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace MatroskaBatchFlow.Core.Services;

/// <summary>
/// Scans directories for files based on specified options and analyzes them using MediaInfo.
/// </summary>
/// <param name="logger">
/// The logger for recording scan operations.
/// </param>
public partial class FileScanner(IOptionsMonitor<ScanOptions> optionsMonitor, ILogger<FileScanner> logger) : IFileScanner
{
    /// <summary>
    /// The options for reading MediaInfo's JSON output. They are shared because new options rebuild their type metadata.
    /// </summary>
    private static readonly JsonSerializerOptions _mediaInfoJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
        Converters = { new MediaInfoTextJsonConverter() }
    };

    /// <summary>
    /// The options used for scanning directories and filtering files.
    /// </summary>
    private readonly ScanOptions _options = optionsMonitor.CurrentValue;

    /// <summary>
    /// List of scanned files containing their paths and MediaInfo parsed results.
    /// </summary>
    private readonly List<ScannedFileInfo> _scannedFiles = [];

    /// <summary>
    /// Scans the directory for files that match the specified filtering options.
    /// </summary>
    /// <param name="files">An array of <see cref="FileInfo"/> objects representing the files to scan.</param>
    /// <returns>A collection of <see cref="ScannedFileInfo"/>.</returns>
    /// <exception cref="ArgumentException">Thrown when no files are provided for scanning.</exception>
    public async Task<IEnumerable<ScannedFileInfo>> ScanAsync(FileInfo[] files, IProgress<(int current, int total)>? progress = null)
    {
        if (files == null || files.Length == 0)
            throw new ArgumentException("No files provided for scanning.", nameof(files));

        LogScanningFiles(files.Length);
        var filePaths = files.Select(f => f.FullName).ToList();
        var scannedFiles = await AnalyzeFilesWithMediaInfoAsync(filePaths, progress);

        _scannedFiles.Clear();
        _scannedFiles.AddRange(scannedFiles);
        LogScanCompleted(_scannedFiles.Count);
        return scannedFiles;
    }

    /// <summary>
    /// Scans the directory for files and analyzes them using MediaInfo.
    /// </summary>
    /// <returns> A collection of <see cref="ScannedFileInfo"/>.</returns>
    public async Task<IEnumerable<ScannedFileInfo>> ScanWithMediaInfoAsync()
    {
        EnsureDirectoryExists();
        LogScanningDirectory(_options.DirectoryPath, _options.Recursive);
        var files = await Task.Run(() => GetFilteredFiles().ToList());
        LogFilesFound(files.Count);
        var scannedFiles = await AnalyzeFilesWithMediaInfoAsync(files);

        _scannedFiles.Clear();
        _scannedFiles.AddRange(scannedFiles);

        return scannedFiles;
    }

    /// <summary>
    /// Gets the list of scanned files.
    /// </summary>
    /// <returns>A collection of <see cref="ScannedFileInfo"/>.</returns>
    public IEnumerable<ScannedFileInfo> GetScannedFiles() => _scannedFiles;

    /// <summary>
    /// Ensures that the directory specified in the options exists.
    /// </summary>
    /// <exception cref="DirectoryNotFoundException">Thrown when the directory does not exist.</exception>
    private void EnsureDirectoryExists()
    {
        if (!Directory.Exists(_options.DirectoryPath))
            throw new DirectoryNotFoundException($"Directory: '{_options.DirectoryPath}' does not exist.");
    }

    /// <summary>
    /// Retrieves files from the directory based on the filtering options.
    /// </summary>
    /// <returns>A collection of <see cref="string"/> file paths that match the filtering criteria.</returns>
    private IEnumerable<string> GetFilteredFiles() => FolderFileFinder.FindFiles(
        _options.DirectoryPath,
        _options.AllowedExtensions,
        _options.Recursive,
        _options.ExcludeHidden);

    /// <summary>
    /// Parses the JSON MediaInfo summary into a <see cref="ScannedFileInfo"/> object.
    /// </summary>
    /// <remarks>
    /// An unreadable summary must not stop the scan of the other files. That file gets no scanned tracks, so it is
    /// reported as unsupported.
    /// </remarks>
    /// <param name="json">The JSON output of MediaInfo.</param>
    /// <param name="filePath">The path of the scanned file.</param>
    /// <returns><see cref="ScannedFileInfo"/></returns>
    /// <exception cref="InvalidOperationException">Thrown when the JSON output has no result.</exception>
    private ScannedFileInfo ParseMediaInfoJson(string json, string filePath)
    {
        try
        {
            var mediaInfoResult = JsonSerializer.Deserialize<MediaInfoResult>(json, _mediaInfoJsonOptions)
                ?? throw new InvalidOperationException("Failed to deserialize MediaInfo JSON.");

            return new ScannedFileInfo(mediaInfoResult, filePath);
        }
        catch (JsonException ex)
        {
            LogScanResultUnreadable(ex, filePath);
            return new ScannedFileInfo(new MediaInfoResult(null!, null!), filePath);
        }
    }

    /// <summary>
    ///  Analyzes the specified files using MediaInfo and returns detailed information.
    /// </summary>
    /// <param name="files"> The collection of file paths to analyze.</param>
    /// <returns> A collection of <see cref="ScannedFileInfo"/>.</returns>
    private async Task<IEnumerable<ScannedFileInfo>> AnalyzeFilesWithMediaInfoAsync(
        IReadOnlyList<string> files,
        IProgress<(int current, int total)>? progress = null)
    {
        return await Task.Run(() =>
        {
            var scannedFiles = new List<ScannedFileInfo>();
            var mediaInfo = new MediaInfo();
            var total = files.Count;

            for (var index = 0; index < total; index++)
            {
                var file = files[index];
                mediaInfo.Open(file);
                string info;
                try
                {
                    mediaInfo.Option("Complete", "1");
                    mediaInfo.Option("Output", "JSON");
                    info = mediaInfo.Inform();
                }
                finally
                {
                    mediaInfo.Close();
                }

                // Parse the JSON into a ScannedFileInfo object
                var scannedFile = ParseMediaInfoJson(info, file);
                scannedFiles.Add(scannedFile);
                progress?.Report((index + 1, total));
            }

            return scannedFiles;
        });
    }
}
