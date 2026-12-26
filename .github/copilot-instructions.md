# Matroska Batch Flow - Copilot Instructions

> **Audience**: These instructions are for AI coding assistants, not for human developers.  
> **Human developers**: See [README.md](../README.md) for setup and contribution guidelines.

> **Last Updated**: 2026-12-26
> **Next Review**: When architecture changes, new patterns are introduced, or build commands change
> 
> **Maintenance**: When making significant code changes, update this file and Serena memories to keep them in sync with the codebase.

## Build, Test, and Run Commands

### Quick Reference
```powershell
# Most common commands (run from repository root)
dotnet build MatroskaBatchFlow.sln         # Build entire solution
dotnet test                                # Run all tests
dotnet run --project src/MatroskaBatchFlow.Uno/MatroskaBatchFlow.Uno.csproj -f net10.0-windows10.0.19041
```

### Building
CI and local builds use the .NET 10 SDK selected by `global.json`. Install a .NET 10 SDK even if a newer major version is already installed.

```powershell
# Build the WinAppSDK target (Recommended)
dotnet build src/MatroskaBatchFlow.Uno/MatroskaBatchFlow.Uno.csproj -f net10.0-windows10.0.19041

# Build the Skia Desktop target (Experimental)
dotnet build src/MatroskaBatchFlow.Uno/MatroskaBatchFlow.Uno.csproj -f net10.0-desktop

# Build entire solution
dotnet build MatroskaBatchFlow.sln
```

### Running
```powershell
Tests use Microsoft.Testing.Platform, selected by `test.runner` in `global.json`.
Use the .NET 10 SDK and MTP arguments, not VSTest `--filter`, `--logger`, or `--collect` arguments.

# Run the application (automatically builds if needed)
dotnet run --project src/MatroskaBatchFlow.Uno/MatroskaBatchFlow.Uno.csproj -f net10.0-windows10.0.19041
```

### Testing
dotnet test --project tests/MatroskaBatchFlow.Core.UnitTests/MatroskaBatchFlow.Core.UnitTests.csproj
dotnet test --project tests/MatroskaBatchFlow.Uno.UnitTests/MatroskaBatchFlow.Uno.UnitTests.csproj
dotnet test --project tests/MatroskaBatchFlow.Uno.IntegrationTests/MatroskaBatchFlow.Uno.IntegrationTests.csproj

# Run the bundled MediaInfo compatibility test
dotnet test --project tests/MatroskaBatchFlow.Uno.IntegrationTests --filter-class "*BundledMediaInfoCompatibilityTests"

# Run a specific test class
dotnet test --filter-class "*BatchConfigurationTests"

# Run the unit tests whose behavior depends on the OS (CI also runs these on Linux and macOS)
dotnet test --project tests/MatroskaBatchFlow.Core.UnitTests --filter-trait "Category=PlatformSpecific"
dotnet test --project tests/MatroskaBatchFlow.Uno.UnitTests -p:EnableWindowsTargeting=true --filter-trait "Category=PlatformSpecific"

# Generate TRX results and Cobertura coverage reports
dotnet test --report-xunit-trx --coverlet --coverlet-output-format cobertura
dotnet test tests/MatroskaBatchFlow.Uno.UnitTests/MatroskaBatchFlow.Uno.UnitTests.csproj
dotnet test tests/MatroskaBatchFlow.Uno.IntegrationTests/MatroskaBatchFlow.Uno.IntegrationTests.csproj

# Run a single test by filtering
dotnet test --filter "FullyQualifiedName~BatchConfigurationTests"
```

### Publishing
```powershell
# Use the Publish-Application.ps1 script for various distribution modes
.\Publish-Application.ps1 -BuildType SingleFile    # Self-contained single executable
.\Publish-Application.ps1 -BuildType MultiFile     # Multi-file deployment
.\Publish-Application.ps1 -BuildType Standalone    # Windows release ZIP in artifacts\standalone
.\Publish-Application.ps1 -BuildType Installer     # Per-user x64 Inno Setup EXE in artifacts\installer
.\Publish-Application.ps1 -BuildType Store         # MSIX for Microsoft Store
.\Publish-Application.ps1 -BuildType SelfSigned    # MSIX with self-signed certificate
```

Store upload builds select `Package.Store.appxmanifest` when `UapAppxPackageBuildMode=StoreUpload`; other package builds continue using `Package.appxmanifest` and its self-signed publisher. Keep both manifest versions aligned with `PackageVersion` and `AssemblyVersion` when bumping releases.

To publish a new version end to end (version bump, release files, GitHub release, website version PR, Microsoft Store), follow the [release skill](skills/publish-release/SKILL.md).

Update and Reinstall are based on the unpackaged installer's per-user registration; older installers with the version guard must refuse downgrades even when run silently. `New-WindowsReleaseAsset` writes `Installation.json` next to the executable in the private staging folder for installer and standalone packages. This advisory marker is not an installation record.

## Architecture Overview

### Project Structure
- **MatroskaBatchFlow.Core** - Cross-platform core library containing business logic, file validation, processing engines, and external tool orchestration
- **MatroskaBatchFlow.Uno** - WinUI 3/Uno Platform GUI application (supports WinAppSDK and Skia Desktop)
- **MatroskaBatchFlow.Console** - Reserved for future CLI utility

### Core Components

#### Service Layer
- **File Processing Pipeline**: `IFileScanner` → `IFileValidationEngine` → `IFileProcessingOrchestrator` → `IMkvToolExecutor`
  - `FileScanner`: Discovers and scans `.mkv` files using MediaInfo for metadata extraction
  - `FileValidationEngine`: Validates file consistency using pluggable validation rules
  - `FileProcessingOrchestrator`: Coordinates batch file processing with cancellation support
  - `MkvPropeditExecutor`: Executes `mkvpropedit` commands via `ProcessRunner`
  - **Progress**: `ProcessRunner` passes every output line to an `onOutputLine` callback → `MkvPropeditOutputParser` reads `Progress: N%` → `IProgress<int>` → `FileProcessingReport.Progress` → `BatchExecutionReport.CurrentFile`/`Completed`/`OverallProgress` (canceled files do not count as progress). mkvpropedit only reports progress while it reads the whole file (e.g. `--add-track-statistics-tags`); on Windows `--ui-language en` is added at execution so the output is English
  - **Cancellation**: a running mkvpropedit is never stopped: it edits the file in place, and its progress output reaches us with a delay, so it cannot prove that writing has not started. `MkvPropeditExecutor` passes `CancellationToken.None` to `ProcessRunner` and only checks the caller's token before starting. Cancel lets the current file finish and marks the remaining files `Canceled`
  - `FileProcessingOrchestrator` must not use `ConfigureAwait(false)`: its per-file `Progress<int>` and status changes rely on the captured UI context
  - **Refreshing processed files**: successfully processed files are marked stale, and the next import rescans them in `RefreshStaleMetadataStage`. It replaces each `FileList` entry in place, because removing the only file empties the batch and clears every edit

- **Folder drops**: `InputViewModel.OnFilesDroppedAsync` passes dropped files and folders together to `IBatchOperationOrchestrator.ImportFilesAsync(files, folders)`. Only then does the import pipeline start with `FindFilesInFoldersStage`, so file-only imports skip its overlay. The stage uses Core's `FolderFileFinder` to add files with one of the `SupportedFormat.Extensions` (only `.mkv` today), the same list the checks use, so it never reads `ScanOptions` from `appsettings.json`. It skips hidden files and folders inside each dropped folder, as Explorer does by default (this also skips the Recycle Bin and, on Linux and macOS, dot folders), searches folders that only have the System attribute, searches subfolders only when `UserSettings.Input.IncludeSubfolders` is on (off by default), skips unreadable folders, always searches the dropped folder itself (drive roots are hidden System folders), adds each path once and sorts each folder's files with `FolderFileFinder.PathOrder`. When a drop leaves nothing to import, it sends `NoFilesInFoldersMessage`, which `MainPage` turns into a localized dialog. Dropped items without a file system path, such as folders on a phone or camera connected over USB, are skipped and reported with `DropItemsWithoutPathMessage`. Network shares have a path and are added normally, and the rest of the drop is still imported. Dropped files are never filtered by extension, so unsupported ones still reach the checks

- **Validation System**: Rule-based validation with three strictness modes (Strict, Lenient, Custom)
  - Rules implement `IFileValidationRule` (e.g., `TrackCountConsistencyRule`, `LanguageConsistencyRule`)
  - Results are severity-based: Error, Warning, Information
  - Cross-file property comparison rules (e.g., `DefaultFlagConsistencyRule`, `ForcedFlagConsistencyRule`, `LanguageConsistencyRule`) use `RollingReferenceComparer` to handle batches where files have different track counts: for each track position, the first file that has that position serves as the rolling reference for all subsequent files
  - `FileFormatValidationRule` is a mandatory first stage, registered separately from consistency rules. Unsupported inputs block in every mode and never enter track comparisons. Results carry `ValidationCheckKind` and structured `ValidationComparison` evidence; per-position snapshots include matching files and exclude absent slots. Track-count evidence includes all supported files, including zero counts.
  - `FileCheckSummary` groups findings by kind, severity, track type and numeric position; never parse diagnostic messages to build the UI. Input's Batch checks column counts participation rather than faults. The Validation page groups positions by property within Blocking and Advisory. A file filter scopes checks and removal, not the batch distribution. Expand scanned values for filenames. The separate absent-slot row is the supported batch minus participants; its files do not count as participants. Removing unsupported inputs uses the existing removal/revalidation pipeline. Neither a reference nor a majority is assumed correct.

- **Configuration Management**: `IBatchConfiguration` tracks file-level settings and global per-slot `TrackIntent` collections
  - Like the other tabs, the Validation tab keeps its `FileCheckVisit` (file scope, topic and expanded raw value keys) when opened from the navigation bar; revalidation restores it against live results. Input's per-file shortcuts pass a file-scoped visit, and the Input toolbar and review banner pass a fresh batch-wide visit. Null identifies an absent slot; an empty string identifies an unspecified value on an existing track. `TrackCheckInspection` opens the batch-wide track editor at the check's position. The app has no Back navigation.
  - `IBatchTrackConfigurationInitializer`: Expands global track intent collections from scanned files. An import adds the slots of every new file first and then runs the rules once, because each rule reads the whole batch. The batch title comes from the file passed to `IFileProcessingEngine.Apply`: the last supported file of the import
  - Only supported files (`ScannedFileInfo.IsSupported`) create track slots or seed defaults through `IFileProcessingEngine` rules
  - `ITrackIntentFactory`: Creates `TrackIntent` instances from scanned track data

#### Presentation Layer (MVVM + Messaging)
- **Architecture**: MVVM with CommunityToolkit.Mvvm (source generators for commands/properties)
- **UI localization**: The footer, review banner and validation workflow expose reasons, counts, topics and raw evidence. Views bind dynamic wording through `UiText` / `ValidationText` and use `x:Uid` for fixed labels. English defaults live in `Strings/en/Resources.resw`; translations use matching keys in `Strings/<language>/`. Both package manifests use `Language="x-generate"`, so every `Strings/<language>/` folder becomes a language the Microsoft Store lists. Only add a folder with a complete translation. Use complete counted phrases. Every phrase is one complete string: insert only numbers, file names, scanned values or complete phrases separated by punctuation, never a translated word into a sentence. Phrases that name a track type use one key per type (`<Key>Audio` / `<Key>Video` / `<Key>Subtitle`), and a word used in different contexts gets a separate key per context. Never write a supported extension or container into a phrase: insert `SupportedFormatText.Extensions` or `.Containers` (the `SupportedFormat` lists joined with `SupportedFormatListSeparator`), and pick a `Single`/`Multiple` key by the list's count when the wording depends on it. Do not group, sort, restore selection or identify unsupported formats by localized strings.
- **Accessible names**: A control whose label is a separate `TextBlock` needs its own `AutomationProperties.Name`, set through `x:Uid` in `Resources.resw`. Name the setting it belongs to, for example `Modify default flag` and `Default flag: Yes`, and keep the visible text in the name. Screen readers read `ComboBox` entries through the item's `ToString()`, not its template, so `TrackIntent.ToString()` must match the visible track label. Set `IsTabStop="False"` on a `ContentControl` that only groups other controls, otherwise it is a nameless Tab stop
- **Messaging**: Uses `WeakReferenceMessenger` for loosely-coupled communication between ViewModels and Views
  - Message types in `Messages/` folder: `DialogMessage`, `ExceptionDialogMessage`, etc.
- **Navigation**: `INavigationService` handles page navigation with `INavigationAware` interface for lifecycle hooks
- **Services**: Interface-first design with contracts in `Contracts/Services/` and implementations in `Services/`

#### Key Services
- `IFileListAdapter`: Manages the collection of scanned files with add/remove operations
- `IValidationSettingsService`: Manages validation strictness modes and track-level severity settings
- `IThemeApplierService`: Applies Light/Dark/System themes
- `IUIPreferencesService`: Persists user preferences via `WritableJsonSettings<T>`
- `ICriticalAdvisoryService`: At launch, publish applicable cached warnings immediately and refresh only `/advisories/v1.json` in the background when due (24h after success, 2h after failure). The default-on `UI.CheckForCriticalAdvisories` preference applies to all distributions. Release and advisory versions use SemVer 2.0.0, including prerelease precedence. Re-evaluate cached warnings locally against the installed version and optional `affectedTargets` (all specified fields in any one rule). Both feeds use version-grouped releases with explicit `stable`/`preview` channels and target installation methods. Keep full release history on the website, not in client feeds. When changing the feed contract, `/updates/v1.json` contains only the newest release per channel and target regardless of advisories; advisory `availableReleases` contains only the newest unaffected releases per channel and target. Add a separate compact history feed only if an in-app history view is introduced. Update the website and client together; the current client parser still accepts grouped full history. Feeds must stay readable by released clients: ignore unknown fields everywhere, so new fields may only widen a target rule (a rule left without known fields warns every target). Skip releases on channels other than `stable`/`preview`. An advisory whose `requires` names a feature this build does not support warns its whole version range and disables recommendations. Malformed values, versions and limits still reject the feed. macOS is not a target yet: no `macos` platform or `dmg` installation until it ships. The advisory feed includes all approved targets. Match targets by OS, process architecture, framework and distribution. Store candidates must be explicitly confirmed. Installer and standalone share a direct release but retain their own method when checking candidate risks. An unknown method cannot trigger a method-specific warning, but a possible risk rules out a recommendation. Neither activation nor Apply waits for the network. Show new advisories once per session, deferring the dialog during batch operations. Apply never checks, prompts for or blocks on advisories.
  - `/updates/v1.json` is for regular direct update discovery, never a prerequisite for warnings. The feeds share an opaque website `revision`, not a client cache or a freshness clock. The cache reads only dedicated advisory snapshots. Flat release lists and combined snapshots were never used by a released client and are not supported. Validate release entries even on unknown channels before excluding them from recommendations. Invalid release candidates disable recommendations without hiding valid warnings. History-only release targets have no installation methods and can never be recommended. Only a complete, valid empty advisory feed withdraws all warnings.
  - Reject incompatible known release installation methods without rejecting future target or method identifiers. Release targets may omit `publishedAt`, but a supplied value must be an explicit UTC timestamp, not `null`.
  - App and website feed versions must limit each SemVer core component (`major`, `minor`, `patch`) to `Int32.MaxValue` (`2147483647`). Do not apply that limit to prerelease identifiers or build metadata.
  - Resolve `CriticalAdvisoryService` on the UI thread. It captures that synchronization context for `Warnings` and `WarningsChanged`. Reserve the shared refresh before notifying subscribers and recheck cancellation before publishing. A direct MSIX requires an explicit direct MSIX release, not the shared installer/ZIP download.
  - `Version details` always shows the saved facts locally. Offer the article separately without probing connectivity. Reload `ISnapshotStore<UpdateCache>` before each check, including on re-enable. Compare the saved feed under the file lock before publishing a response so a delayed request cannot undo another instance's refresh. Keep a validated download in memory if saving fails. Only a new valid feed can supersede it, not an unchanged or unreadable cache. Reserve `IWritableSettings<T>` field merges for independent preferences.
- `ITaskbarProgressService`: Shows batch progress on the taskbar button via COM `ITaskbarList3` (source-generated COM interop in `Services/Interop/`, hence `AllowUnsafeBlocks` in the Uno project). Works on WinAppSDK and on Skia Desktop when running on Windows (HWND via `Uno.UI.Xaml.WindowHelper.GetNativeWindow`); no-op elsewhere. Call it on the UI thread
- `IExternalLinkService`: Opens web pages in the default browser via `Launcher`, logging failures instead of throwing. Project URLs live in `Helpers/ProjectLinks`; the support link points to the website's sponsor page, not to donation platforms. The heart next to Settings shows a flyout (a `NavigationViewItem` with `SelectsOnInvoked="False"` and `FlyoutBase.AttachedFlyout`, shown by `NavigationViewService`) whose button opens that page. Support hearts use the `Helpers/SupportHeart.Icon` attached property to fill in the website's pink (`SupportHeartBrush` in `App.xaml`) on hover
- **Long-running operations** use the shared `OperationOverlay` control with an `OperationOverlayState` record: `InputPage` shows it for scans (via `IInputOperationFeedbackService`), and `MainPage` covers the whole window with it while `MainViewModel` processes a batch (with a Cancel button, navigation and command bar disabled)
- **Results page**: `IBatchHistoryService` keeps finished runs (`BatchRunRecord`/`FileRunRecord`) newest first in `BatchHistory.json` in local app data. `MainViewModel` adds a run after processing; `ActivationService` loads history at startup. History writes reload and merge under an exclusive `.lock` sidecar (`Utilities/FileLock`), preserve unreadable, unsupported or incomplete history (required IDs, timestamps, paths and statuses; valid enum values; no duplicate run IDs), and keep new runs in memory when saving fails; after a failed save, show the history that was just read so runs another instance removed do not reappear.
  - Each successful clear writes a fresh non-empty `ClearId` (format v3). An add opens a snapshot before waiting for either lock and keeps its marker across retries. Compare markers for equality, never order by the clock or `RecordedAt`. Marker-free writes remain v1; a v2 `ClearedAt` is required, non-default and treated as an opaque marker. If the starting marker was unreadable and the next clear marker is unfamiliar, keep the run visible with the unsaved warning, outside persisted retention, without writing it back. A later clear removes it.
  - Publish an existing history file with `File.Replace` while holding the sidecar; only move on first creation. On Windows `File.Move(..., overwrite: true)` can fail even with a delete-sharing snapshot reader. `BatchHistoryProcessTests` exercise replacement, lock exclusion and retention with a second process on Windows, Linux and macOS.
  - Loading shows all saved runs when the limit cannot be read, and a failed load is retried when the Results page opens. If adding a run cannot read the persisted limit, save all runs without trimming rather than keeping them only in memory. A null `UserSettings.BatchHistory` section is invalid; the history page still shows saved runs when its limit cannot be read. Before trimming, history operations reload `UserSettings.BatchHistory.MaxRuns` from disk while holding the history lock, so another process cannot apply its stale retention limit. Confirming a lower limit writes the trimmed history before saving the limit, so a failed change never leaves a lower saved limit that would remove unconfirmed runs later. If saving the limit fails after trimming, the service restores the prior history file and keeps the observable run list untouched; if rollback also fails, it reports that confirmed runs remain removed and marks recovery as required. Keep pending runs and publish the trimmed list only after all required history and settings writes succeed. Save the limit with the `UpdateAsync` overload that takes a restore delegate: if saving fails, it restores the cached limit and drops the rejected value before releasing the settings lock, so a queued settings save cannot persist it. Cancel is unavailable while a confirmation is being saved. The Settings page refreshes its limit from disk on navigation without treating the refresh as a user edit, and skips refresh while an edit is pending or a save is in progress. Cancel, or entering the limit in effect again, closes the save error. On navigation, a failed edit that does not wait for confirmation is discarded so the page shows the limit in effect; a failed confirmation stays pending. The service checks the confirmed removal count under the lock. Clear failures are reported without clearing visible runs. While listed runs are kept only in memory, `IBatchHistoryService.HasUnsavedRuns` (raised by `HasUnsavedRunsChanged`, recomputed before each operation releases the history lock) opens a Results page warning that they are lost if the app closes before a later save succeeds.
  - The saved-result flyout separates activation (view the result) from per-row removal. Confirmations use stable run IDs and preserve the viewed run, filter and expanded rows if they survive. Bulk clear removes only IDs captured when the user confirms the displayed count; a later run remains. Keep removal and recovery controls disabled while history changes are in progress.
  - Recovery remains available even with zero rows. Under the history lock, compare listed IDs with freshly merged disk and unsaved runs. If a repaired file omits previously listed results, do not change disk or the list until the user chooses to keep saved history or restore those exact IDs; require a fresh choice if the missing-ID set changes, and fresh reset confirmation if the file becomes unreadable. Apply the persisted retention limit before writing or reporting success; do not rewrite repaired history when no write is needed.
  - Settings observes `IBatchHistoryService.HasUnreadableHistory`: show the saved limit read-only, clear pending removal confirmations and direct the user to Results → Recover history. Re-enable editing after successful recovery without replaying a discarded change. Keep ordinary storage failures distinct.
  - `BatchResultsViewModel` presents `BatchRunSummary`, `BatchResultCounts` and observable `FileResultItem` rows. Each summary retains its rows' expansion state. Pending and running statuses distinguish an unexpected interruption from cancellation; a running file may already have changed. Skipped means no applicable changes, not that scanned metadata matched settings. `ResultsText` selects localized wording by status; errors, warnings and display-only command diagnostics are shown verbatim.
  - For a selected batch, all seven summary tiles remain visible, including zero counts. Each tile explains its count in a hover tooltip and exposes it as accessibility help. The file filter only offers outcomes that occurred in that batch.
- `IBatchOperationGate`: ensures batch-changing pipeline runs (import, removal, revalidation via `PipelineRunner`) and batch processing never overlap, because processing builds each file's arguments from the live configuration. Pipeline runs wait for the gate; processing only starts if it is free (`CanProcessBatch` is false while it is busy) and does all its checks while holding it

### External Dependencies
- **MediaInfo**: Media file analysis (embedded library via P/Invoke)
- **MKVToolNix (`mkvpropedit`)**: Direct container property editing without re-encoding
- **Uno Platform SDK**: Cross-platform UI framework (version managed via `global.json`)

## Key Conventions

> **For detailed code style guidelines**, see `.serena/memories/code_style_and_conventions.md`  
> This includes formatting rules, naming conventions, control flow patterns, and testing standards.

### Code Organization
- [Keep conditions focused](../.serena/memories/code_style_and_conventions.md#keep-conditions-focused): split independent checks into guards or named helpers. Never hide mutations inside a compound condition.
- Add a short comment explaining the intent and non-obvious rules of any complex regular expression.
- **Never use #region/#endregion blocks** in C# or PowerShell code
  - Organize code with clear comments and whitespace instead
  - Keep sections separated visually without folding directives

### XML Documentation Comments
- Document public APIs, including each positional record parameter (`<param>`) and the members of new enums
- **Always put `<summary>` on its own lines**, never `/// <summary>Text</summary>`:
  ```csharp
  /// <summary>
  /// Gets whether the history must be recovered before it can change.
  /// </summary>
  /// <param name="decision">The user's choice, or <see langword="null"/> before one is asked for.</param>
  ```
- Write `<param>`, `<returns>`, `<exception>` and `<typeparam>` on a single line
- Start property summaries with "Gets", "Gets or sets" or "Gets whether"

### Logging Pattern
- Use **LoggerMessage source generators** for high-performance logging
- Logging definitions go in separate `*.Logging.cs` partial class files
  ```csharp
  // MainViewModel.Logging.cs
  public partial class MainViewModel
  {
      [LoggerMessage(Level = LogLevel.Warning, Message = "Batch processing aborted: {ErrorMessage}")]
      private partial void LogBatchProcessingAborted(string errorMessage);
  }
  ```
- All services and ViewModels requiring logging should follow this pattern

### MVVM Patterns
- ViewModels inherit from `ObservableObject` (CommunityToolkit.Mvvm)
- Use `[ObservableProperty]` source generator for properties (avoid manual `INotifyPropertyChanged`)
- Use `[RelayCommand]` source generator for commands
- Global usings in `GlobalUsings.cs` make common types available project-wide
- Track-specific ViewModels inherit from `TrackViewModelBase`

### Dependency Injection
- All services registered as **singletons** in `ServiceCollectionExtensions.cs`
- Interface-first design: all services have an `I{ServiceName}` interface
- Service lifetimes: Singleton for all app services (no scoped/transient)

### Testing
- **xUnit v3** for all test projects with `[Fact]` and `[Theory]` attributes
- **Microsoft.Testing.Platform** for `dotnet test` on .NET 10, with `coverlet.MTP` for coverage and xUnit's built-in TRX reporter
- **NSubstitute** for mocking
- **Builder pattern** for test data construction (e.g., `MediaInfoResultBuilder`)
- Builders marked with `[ExcludeFromCodeCoverage]`
- Test classes organized to mirror source structure
- Unit tests whose result depends on the OS (real file attributes, permissions, hidden dot files, or code that checks `OperatingSystem.IsWindows()`) get `[Trait("Category", "PlatformSpecific")]` on the class or method. Windows runs every test; the `platform-specific` CI job runs only these Core and Uno unit tests on Linux and macOS. A test that needs something the repository only bundles for some platforms keeps the trait and skips itself elsewhere with `SkipUnless`, as `FileScannerTests` does for MediaInfo on macOS. Raise the job's `--minimum-expected-tests` counts when adding such tests; the Core count is set per OS in its matrix, and skipped tests do not count. Tests that fake `IPlatformService` for both platforms already run both branches on Windows and need no trait
- Bundled binary compatibility tests scan two [synthetic Matroska fixtures](../tests/MatroskaBatchFlow.Uno.IntegrationTests/Fixtures/README.md) on Windows and Linux. Both have one video, two audio, and two subtitle tracks with the same metadata. One is written by FFmpeg, the other by mkvmerge, which adds padding, chapters and IETF language elements like most users' files. Windows also uses the bundled `mkvpropedit.exe` to edit the title, video track, and second audio and subtitle tracks. Rescanning verifies the edits and that neighboring tracks keep their metadata.

### Settings and Configuration
- `appsettings.json` for app configuration with DataAnnotations validation via `ConfigurationValidator`
- User settings persisted via `WritableJsonSettings<T>` (writes to local app data as `UserSettings.json`). `UpdateAsync` runs its delegate once and writes only the values it changed over the saved file, under a `.lock` sidecar, so app instances keep each other's settings; a missing or unreadable file is replaced. If persistence fails, only delegate changes remain pending for retry; unrelated cache refreshes are not written. If a failed change must not be retried, pass a restore delegate to `UpdateAsync`; it restores the cache and removes those pending values before the next update can run. Make every change inside the delegate. `ReadFromDiskAsync` returns defaults only for a missing file and throws when the file cannot be read
- Settings/configuration models use `sealed class` with mutable properties for JSON serialization
- Use `record` types for immutable data transfer objects (e.g., `MatroskaLanguageOption`)
- Configuration validation failures show custom error window before app launch

### Central Package Management
- All package versions managed centrally in `Directory.Packages.props`
- `<ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>` in `Directory.Build.props`
- Uno SDK version specified in `global.json` (see that file for the current `"Uno.Sdk"` version)
- CommunityToolkit controls come from different packages per target: `CommunityToolkit.WinUI.Controls.*` for `net10.0-windows10.0.19041`, `CommunityToolkit.Uno.Controls.*` for `net10.0-desktop` and `net10.0` (including the test projects). The XAML namespace is `CommunityToolkit.WinUI.Controls` for both
- An `Uno.Sdk` update can raise the `Microsoft.Extensions.*` versions it needs. Raise the pins in `Directory.Packages.props` to match, otherwise restore fails with NU1605

### Target Frameworks
- **WinAppSDK target**: `net10.0-windows10.0.19041` (Primary, fully supported)
- **Skia Desktop target**: `net10.0-desktop` (Experimental, cross-platform)
- Build for WinAppSDK by default unless explicitly testing Skia

### Collection Types
- Use `ImmutableList<T>` for read-only reference data (e.g., language lists)
- Use `ObservableCollection<T>` for mutable collections that need change notifications
- Use `ReadOnlyObservableCollection<T>` to expose mutable collections publicly while preventing external modification
- Use `UniqueObservableCollection<T>` (custom type) for collections requiring uniqueness constraints (e.g., file lists)

### Platform-Specific Code
- Use `#if WINDOWS10_0_19041_0_OR_GREATER` for WinAppSDK-specific code
- Use `#if __DESKTOP__` for code that needs `Platforms/Desktop`. `__UNO_SKIA__` is also defined for the plain `net10.0` target the test projects use
- In XAML, use `win:` for WinAppSDK only and `not_win:` (`xmlns:not_win="http://uno.ui/not_win"`, listed in `mc:Ignorable`) for the Uno targets. Uno 7 removed `skia:` and `not_skia:`; it ignores `skia:` content on every target and reports only warning UXAML0007
- Platform-specific implementations go in `Platforms/` folders
- Keep platform-specific code isolated; prefer abstractions in Core library

### Error Handling
- Configuration validation failures show custom error window before app launch
- All exceptions during batch processing are captured and reported via `FileProcessingReport`
- Use `ExceptionDialogMessage` to show error dialogs to users
- Log exceptions with appropriate severity using LoggerMessage source generators

### Performance Considerations
- `FileScanner` uses parallel processing for large file sets
- `FileProcessingOrchestrator` supports cancellation via `CancellationToken`
- Validation rules run in sequence; early validation failures can prevent file processing
- ObservableCollection operations on UI thread; batch updates should be marshaled appropriately

### Important Files and Paths
- **appsettings.json**: Application configuration (validated on startup)
  - `MkvPropeditPath`: Path to mkvpropedit executable (default: `"mkvpropedit"`)
  - `LanguageOptions.FilePath`: Path to languages.json (default: `"Resources\\languages.json"` in config)
  - `ScanOptions`: Folder scan settings for `FileScanner.ScanWithMediaInfoAsync`, which only the Console project calls. The app does not read them: folder drops use `SupportedFormat.Extensions` and `UserSettings.Input.IncludeSubfolders`
- **Resources/languages.json**: ISO 639-2 language codes with display names
- **Binaries/**: Native libraries (MediaInfo.dll, mkvpropedit.exe for Windows; libmediainfo.so for Linux)
- **User settings**: Stored in local app data folder via `WritableJsonSettings<T>`

## Common Workflows

### Adding a New Service
1. Create interface in `Core/Services/` or `Uno/Contracts/Services/`
2. Implement in corresponding implementation folder
3. Add `.Logging.cs` partial class if service needs logging
4. Register in `ServiceCollectionExtensions.cs` (typically as singleton)
5. Update relevant ViewModels to inject and use the service

### Adding a New Validation Rule
1. Create class implementing `IFileValidationRule` in `Core/Services/FileValidation/`
2. Add rule-specific logic in `Validate()` method
3. Return `FileValidationResult` with appropriate severity
4. If the rule compares a track property across files (e.g., a flag or tag), use `RollingReferenceComparer.Compare()`: build a `List<List<T>>` matrix (rows = files, columns = track values per position) and delegate comparison to the comparer — it handles unequal track counts automatically
5. Register rule in `ServiceCollectionExtensions.AddFileValidationRules()` method
6. Write unit tests in `tests/MatroskaBatchFlow.Core.UnitTests/Services/FileValidation/`

### Adding a New Page/ViewModel
1. Create ViewModel inheriting `ObservableObject` in `Uno/Presentation/`
2. Add `.Logging.cs` partial class if logging is needed
3. Create corresponding `.xaml` and `.xaml.cs` page files
4. Register page in `PageService.cs` Configure method
5. Add navigation menu item in `Shell.xaml` if needed
6. Implement `INavigationAware` if page needs lifecycle hooks

### Working with Track Configurations
1. Track-specific ViewModels inherit from `TrackViewModelBase`
2. Use `_suppressBatchConfigUpdate` flag when bulk-updating properties to prevent excessive batch config updates
3. Track collections are `ObservableCollection<TrackIntent>` for change notifications
4. `TrackIntent` stores direct values (`Name`, `Language`, `Default`, `Forced`, `Enabled`) plus `ShouldModify*` flags
5. Suggested values (`Is*UserSet` is false) follow the file list. The rules derive them again after an import and, through `RefreshTrackDefaultsStage`, after a removal. When the file list changes, `BatchConfiguration` marks every value whose change is switched on as user-set, because a value can only be edited while its change is on. Reset clears that mark and derives the value again

### Debugging Batch Processing
1. Check `BatchExecutionReport` in `IBatchReportStore` for detailed results
2. Review `FileProcessingReport` for per-file status and errors
3. Enable Debug logging in Settings UI or appsettings.json
4. Check `mkvpropedit` command arguments in debug output before execution
5. Use `MkvPropeditArgumentsDialog` to preview generated commands

## Common Gotchas and Troubleshooting

### Build Issues
- **UNOB0019 in Release CI builds**: Restore with `dotnet restore MatroskaBatchFlow.sln --property:Configuration=Release` before building Release with `--no-restore`. A default Debug restore enables Uno DevServer build assets, which cannot be used in optimized builds. Keep Release optimization enabled.
- **Missing packages**: Run `dotnet restore` from solution root
- **Wrong target framework**: Ensure `-f net10.0-windows10.0.19041` is specified
- **Uno SDK version mismatch**: Check `global.json` for correct SDK version
- **UNOB0029 for a helper executable**: An executable that only references the Uno project, such as `tests/MatroskaBatchFlow.HistoryPeer`, needs `UnoDisableUNOB0029Validation=true`. Test projects are exempt
- **WinAppSDK issues**: Ensure Windows 11 SDK is installed
- **Single-file exe crashes with `ClassFactory cannot supply requested class` at `Application.Start`**: The embedded app manifest lacks WinAppSDK's `loadFrom='%MICROSOFT_WINDOWSAPPRUNTIME_BASE_DIRECTORY%...'` DLL redirection, which is only generated when `PublishSingleFile=true`. WinAppSDK does not regenerate the manifest when that property changes, so the `InvalidateWindowsAppSDKManifestOnRedirectChange` target in the Uno csproj deletes it when the mode changes. Keep that target while publishing single-file
- **MSB3073 `XamlCompiler.exe exited with code 1` without any message (WinAppSDK target)**: The incremental XAML compiler state in `obj` is stale, for example after renaming a XAML control or when IDE design-time builds ran at the same time. Run `dotnet build-server shutdown`, delete `src/MatroskaBatchFlow.Uno/obj/Debug/net10.0-windows10.0.19041` and the matching `bin` folder, then build again

### Runtime Issues
- **Configuration validation fails**: Check appsettings.json against DataAnnotations in model classes
- **mkvpropedit not found**: Set `MkvPropeditPath` in appsettings.json or Settings UI
- **Languages not loading**: Verify `Resources/languages.json` exists and is valid JSON
- **File scanning fails**: Check file permissions and ensure MediaInfo.dll is in Binaries folder
- **Skia Win32 file drops stall on drag-enter**: The Windows Skia host wraps Uno's OLE drop target and hides `FileGroupDescriptorW`/`FileContents` when `CF_HDROP` paths are available. If installation fails, check the application log for `Failed to install the Skia Win32 drag-and-drop workaround.` Linux and macOS continue using Uno's native drop targets; virtual-file drops without `CF_HDROP` retain Uno's original behavior.
- **`Class not registered` (0x80040154) in `DeploymentManagerAutoInitializer` when starting the WinAppSDK app**: The build expects an installed MSIX with the Windows App Runtime, but the exe was started directly. Keep `WindowsAppSDKSelfContained=true` for the Windows target in the Uno csproj. Uno 7 no longer sets it for MSIX builds, which is the default build type. It also keeps the Store package independent of an installed runtime
- **Blank Skia window, or Uno tests failing with `Failed to load 'icuuc77'`**: Uno generates an ICU initializer into every executable target. The Uno csproj skips it only for the plain `net10.0` target, which has no ICU libraries. Keep both `SkipIcuDataInitializerGenerator` and its `CompilerVisibleProperty` conditional: the generator also skips when the value is empty, and without the initializer the desktop window stays blank with no error in the app log

### Testing Issues
- **Tests fail to discover**: Ensure xUnit v3 test adapter is installed
- **Mock setup complexity**: Use NSubstitute's fluent API and builder pattern for test data
- **Integration test isolation**: Each test should use its own service container
- **Global messenger in tests**: Tests that use `WeakReferenceMessenger.Default` must join `[Collection(MessengerCollectionDefinition.Name)]`, because `InputViewModelTests` resets the messenger after each test

### Common Code Patterns to Avoid
- Don't use #region/#endregion blocks (use comments and whitespace)
- Don't write single-line summaries (`/// <summary>Text</summary>`); open and close `<summary>` on their own lines
- Don't manually implement INotifyPropertyChanged (use `[ObservableProperty]` source generator)
- Don't create commands manually (use `[RelayCommand]` source generator)
- Don't register services as scoped/transient unless necessary (use singleton)
- Don't update ObservableCollections from background threads (marshal to UI thread)

## Security and Privacy

- **No secrets in code**: Never commit API keys, passwords, or certificates to source control
- **User data**: Information-level logs never include media file paths, titles or track names (mkvpropedit arguments can contain all three); log those at Debug level. Warnings and errors may include them for the affected file, because they are needed to diagnose the problem. No file content is logged
- **External tools**: mkvpropedit gets its arguments as a single string. Put every title, track name, language and path through `CommandLineArgument.Quote`, which escapes quotes and backslashes. Never add the quotes by hand or reject these characters: titles and track names can contain any text
- **File operations**: All file modifications require explicit user action (no automatic writes on scan)

## Commit Message Standards

**Copilot MUST follow [Conventional Commits 1.0.0](https://www.conventionalcommits.org/en/v1.0.0/) specification when generating commit messages.**

### Format
```
<type>[optional scope]: <description>

[optional body]

[optional footer(s)]
```

### Required Types
- `feat:` - A new feature (correlates with MINOR in SemVer)
- `fix:` - A bug fix (correlates with PATCH in SemVer)

### Recommended Types
Additional types from @commitlint/config-conventional (Angular convention):
- `build:` - Changes to build system or dependencies
- `chore:` - Maintenance tasks
- `ci:` - CI/CD configuration changes
- `docs:` - Documentation changes
- `style:` - Code style/formatting changes (no functional changes)
- `refactor:` - Code refactoring without behavior change
- `perf:` - Performance improvements
- `test:` - Adding or updating tests
- `revert:` - Reverting a previous commit

### Scope (Optional)
Scopes represent **what the change is about** (functional/logical areas), not just physical project locations.

**Common scopes used in this codebase:**

*Project layers:*
- `core` - Core library logic (MatroskaBatchFlow.Core)
- `ui` - Views, XAML, and presentation components
- `vm` - ViewModels and MVVM patterns

*Domain-specific:*
- `validation` - Validation system (rules, engine, strictness modes)
- `processing` - File processing pipeline and batch operations
- `tracks` - Track configuration and track-level logic
- `mkvtools` - mkvpropedit/MediaInfo integration

*Infrastructure:*
- `config` - Configuration and settings
- `logging` - Logging system
- `di` - Dependency injection and service registration
- `nav` - Navigation system

*Tooling:*
- `deps` - Package dependencies
- `dev` - Development tooling

*Documentation:*
- `instructions` - AI assistant instructions (copilot-instructions.md, Serena memories)

*Release:*
- `version` - Version management
- `release` - Release and publishing

> **Note:** `build`, `ci`, `docs`, and `test` are commit **types**, not scopes. Use them as types (e.g., `build: update project files`, `test: add validation tests`).

**When to use a scope:**
- Changes focus on a specific functional area or component
- Examples: `feat(logging): add structured logging`, `fix(config): handle invalid JSON`, `refactor(ui): simplify navigation`

**When to omit the scope:**
- Changes are truly repository-wide or don't fit a single category
- Examples: `chore: update all dependencies`, `docs: update README`

**Multiple scopes:**
- Use comma-separated scopes when changes span multiple areas: `refactor(core,ui): redesign batch processing`

**Expanding scopes:**
- The scopes above are common examples, not an exhaustive list
- Create new scopes when needed for clarity (e.g., `feat(dialogs): add confirmation dialog`)

### Breaking Changes
- **Option 1**: Add `!` after type/scope: `feat(core)!: redesign batch processing API`
- **Option 2**: Use footer: `BREAKING CHANGE: description` (MUST be uppercase)
- Breaking changes correlate with MAJOR in SemVer

### Body (Optional)
- Provide additional context after a blank line
- Free-form text, may contain multiple paragraphs
- **Project preference**: Use bullet points for clarity, without blank lines between items

### Footer(s) (Optional)
Footers follow git trailer format (token: value or token #value):
- `BREAKING CHANGE: <description>` - Breaking change details
- `Refs: #123` - Reference issues
- `Closes: #123` or `Fixes: #123` or `Resolves: #123` - Close issues
- `Reviewed-by:`, `Acked-by:`, `See-also:` - Other standard git trailers

### Examples

**Simple feature:**
```
feat(core): add subtitle track reordering support
```

**Bug fix with body and footer:**
```
fix(ui): prevent UI freeze during large batch operations

- Move batch processing to background thread
- Add progress reporting with cancellation support
- Update MainViewModel to marshal UI updates

Closes: #89
```

**Breaking change with scope:**
```
feat(core)!: redesign track configuration API

- Replace TrackConfiguration with immutable TrackInfo
- Update all track ViewModels to use new API
- Migration guide added to docs/migration.md

BREAKING CHANGE: TrackConfiguration class removed, use TrackInfo instead
Refs: #125
```

**Documentation update:**
```
docs: update README with mkvpropedit installation guide

Refs: #42
```

### Important Rules
- Type and description are REQUIRED
- Description MUST immediately follow the colon and space
- Scope MUST be a noun in parentheses if provided
- BREAKING CHANGE footer MUST be uppercase
- Breaking changes can use `!` in prefix OR footer (or both)
- Tokens other than BREAKING CHANGE are case-insensitive

> **Cross-reference**: Detailed Conventional Commits standards are also in Serena's memory (`.serena/memories/task_completion_checklist.md`). Keep both locations synchronized.

## **CRITICAL: Always Use Serena First (#serena MCP server)**

**Serena is a semantic code analysis toolkit that provides IDE-like capabilities to AI assistants. It's designed for:**
- **Symbol-level code understanding** (finding functions, classes, interfaces by name or semantics)
- **Semantic code search** (finding code by meaning, not just text matching)
- **Relationship analysis** (finding what references a symbol, what a symbol references)
- **Precise code editing** (editing at symbol level, not just text replacement)
- **Memory management** (storing and retrieving architectural knowledge)

> **Learn more**: [Serena GitHub Repository](https://github.com/oraios/serena) | [Serena Documentation](https://oraios.github.io/serena/)

**For ALL code analysis, investigation, understanding, and editing tasks, use Serena semantic tools:**

### **What Serena IS For (Use it!)**
✅ Finding symbols/functions/classes by name or semantic meaning  
✅ Understanding code relationships (what calls what, what implements what)  
✅ Getting symbol-level code overviews without reading entire files  
✅ Editing code precisely at function/class boundaries  
✅ Storing and retrieving architectural knowledge as memories  
✅ Analyzing cross-file dependencies and patterns  
✅ Understanding how components integrate without grep/text search  

### **What Serena is NOT For (Use other tools)**
❌ Simple file viewing (use `view` tool)  
❌ Checking if files exist (use `view` tool)  
❌ Running tests or builds (use `powershell` tool)  
❌ Creating new files from scratch (use `create` tool)  
❌ Simple text replacement (use `edit` tool when you know exact location)  

### **Standard Serena Workflow**
1. **Start with Serena memories**: Use Serena to list memories and read relevant ones for context #serena
2. **Use semantic analysis**: Use Serena to find [symbols/functions/patterns] related to [issue] #serena
3. **Get symbol-level insights**: Use Serena to analyze [specific function] and show all referencing symbols #serena
4. **Create new memories**: Use Serena to write a memory about [findings] for future reference #serena

### **Keeping Serena Memories Up to Date**

**When to update or create Serena memories:**
- After refactoring major components or changing architecture
- When new patterns or conventions are established
- After adding new validation rules, file processing rules, or service types
- When fixing significant bugs that reveal non-obvious behavior
- After updating this copilot-instructions.md file

**Memory maintenance workflow:**
1. Before large changes: Read relevant memories to understand context
2. During implementation: Note significant architectural decisions
3. After completion: Update or create memories to reflect new patterns
4. Tag memories with categories: architecture, validation, processing, ui-patterns, etc.

**Example memory updates:**
- "Updated file-processing-pipeline memory to include new cancellation pattern"
- "Created validation-rules-pattern memory documenting how to implement IFileValidationRule"
- "Updated mvvm-messaging memory with new DialogMessage types"

### **Serena-First Examples**

```
# ✅ GOOD - Using Serena for semantic code analysis:

# Finding code by meaning/purpose
"Use Serena to find functions that handle [specific task] #serena"
"Use Serena to find classes related to [feature/component] #serena"

# Understanding code relationships
"Use Serena to show what calls this function and what it calls #serena"
"Use Serena to find all implementations of [interface/base class] #serena"

# Symbol-level code understanding
"Use Serena to get an overview of symbols in [folder/namespace] #serena"
"Use Serena to analyze how [component A] and [component B] interact #serena"

# Architecture and patterns
"Use Serena to read relevant memories about [system/pattern] #serena"
"Use Serena to find all classes that follow [specific pattern] #serena"

# Before/after major changes
"Use Serena to understand how [system] works before making changes #serena"
"Use Serena to update memory about [new pattern/change] #serena"

# ❌ BAD - Using Serena for simple tasks that don't need semantic analysis:

"Use Serena to check if a file exists" → Use: view tool
"Use Serena to read an entire file" → Use: view tool  
"Use Serena to run tests/builds" → Use: powershell tool
"Use Serena to create a new file" → Use: create tool
```

## Keeping This File Updated

**Update this file when:**
- Build, test, or run commands change
- New architectural patterns are introduced
- Significant conventions or practices are established
- External dependencies are added or updated
- New service types or design patterns are adopted

**Update workflow:**
1. Make code changes
2. Update relevant sections in this file
3. Update Serena memories to match
4. Update "Last Updated" date at the top
5. Commit both code changes and instruction updates together using Conventional Commits format

**Review cadence:**
- Minor updates: As needed when patterns change
- Major reviews: Every 3-6 months or after significant feature additions
- Opportunistic reviews: When Copilot sessions identify gaps or outdated information
