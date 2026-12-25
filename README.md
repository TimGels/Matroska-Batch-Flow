<h1 align="center">
  <a href="https://github.com/TimGels/Matroska-Batch-Flow">
    <img src="Assets/Logo-Medium.png" width="200" alt="Matroska Batch Flow Logo">
  </a>
  <br>
  Matroska Batch Flow
</h1>

<h4 align="center">A powerful tool for batch editing Matroska file properties.</h4>

<p align="center">
  <a href="#what-is-matroska-batch-flow">Introduction</a> •
  <a href="#features">Features</a> •
  <a href="#screenshots">Screenshots</a> •
  <a href="#download">Download</a> •
  <a href="#support-the-project">Support the Project</a> •
  <a href="#development">Development</a> •
  <a href="#contributing">Contributing</a> •
  <a href="#credits">Credits</a> •
  <a href="#license">License</a>
</p>

<div align="center">

[![License: GPL v3](https://img.shields.io/badge/License-GPLv3-blue.svg)](https://www.gnu.org/licenses/gpl-3.0)
[![GitHub Release](https://img.shields.io/github/v/release/TimGels/Matroska-Batch-Flow?logo=github&sort=semver)](https://github.com/TimGels/Matroska-Batch-Flow/releases)

</div>

## Introduction

**Matroska Batch Flow** is a powerful tool for batch processing Matroska (`.mkv`) files, designed to help you efficiently manage and modify large collections. It features a modern graphical user interface built with WinUI 3 and Uno Platform, and integrates [MediaInfo](https://mediaarea.net/en/MediaInfo) for extracting detailed file information, as well as [MKVToolNix's](https://mkvtoolnix.org) mkvpropedit for fast, direct container property editing.

Whether you're an archivist, home theater enthusiast, or anyone who works with Matroska files, Matroska Batch Flow helps you save time and effort. Quickly perform tasks like fixing language tags, updating track names, or preparing files for media servers such as Jellyfin. The tool is suitable for both small batches and large collections, making repetitive editing tasks efficient and ensuring consistency throughout your library.

> [!WARNING]
> This project is currently under active development with no stable release yet. Expect bugs, incomplete features, and breaking changes with pre-release builds.

> [!NOTE]
> Consider [supporting the project](#support-the-project) to help with its continued development.

## Features

| Feature | Description |
| --------- | ------------- |
| **Batch Editing** | Modify container properties (track names, languages, and more) for multiple files at once |
| **Modern GUI** | Intuitive interface built with WinUI 3 and Uno Platform |
| **Drag-and-Drop** | Add files or folders by dragging them into the application |
| **Batch Validation** | Compare track counts and properties across files with Strict, Lenient, or Custom validation |
| **Track Availability Indicators** | Visual indicators showing track coverage across files in your batch |
| **Themes** | Choose between Light, Dark, or System theme |

For instructions on using the application, see the [user guide](https://matroskabatchflow.com/docs/user-guide).

## Screenshots

> [!NOTE]
> Screenshots show the WinUI 3 (WinAppSDK) Windows build.

<details>

<summary>View Screenshots</summary>

<p align="center">
  <img src="Assets/Screenshots/Input-Page.jpg" alt="Input Page" width="800">
  <br><em>Input Page - Add files for batch processing</em>
</p>

<p align="center">
  <img src="Assets/Screenshots/Audio-Config-Page.jpg" alt="Audio Configuration Page" width="800">
  <br><em>Audio Configuration - Edit audio track properties</em>
</p>

<p align="center">
  <img src="Assets/Screenshots/Results-Page.jpg" alt="Results Page" width="800">
  <br><em>Results Page - Review processing results</em>
</p>

<p align="center">
  <img src="Assets/Screenshots/Settings-Page.jpg" alt="Settings Page" width="800">
  <br><em>Settings Page - Customize application preferences</em>
</p>

</details>

## Support the Project

Matroska Batch Flow is free, open-source software built and maintained in my spare time. I built it to help me reduce the tedious task of spending hours manually fixing track properties across hundreds of files. If this tool has been helpful to you, consider supporting its continued development.

Donations can be made as a one-time donation or a recurring sponsorship. Your support helps cover development time and motivates continued development.

<p align="center">
  <a href="https://github.com/sponsors/TimGels"><img src="https://img.shields.io/badge/Sponsor_on_GitHub-ea4aaa?style=for-the-badge&logo=github" alt="GitHub Sponsors"></a>
  &nbsp;
  <a href="https://buymeacoffee.com/timgels"><img src="https://img.shields.io/badge/Buy_Me_a_Coffee-ffdd00?style=for-the-badge&logo=buymeacoffee&logoColor=black" alt="Buy Me a Coffee"></a>
</p>

## Download

Matroska Batch Flow is still in pre-release and is available for Windows from both the Microsoft Store and GitHub Releases.

<a href="https://apps.microsoft.com/detail/9N7D1LQR2WP2">
  <img src="https://get.microsoft.com/images/en-us%20dark.svg" width="180" alt="Get Matroska Batch Flow from the Microsoft Store">
</a>

For a direct download, [GitHub Releases](../../releases) offers two options:

- **Installer:** `MatroskaBatchFlow-<version>-Windows-x64-Setup.exe`. Install for your Windows user without administrator access. Select **Finish** to launch the app, or uncheck **Launch Matroska Batch Flow** to open it later from Start.
- **Standalone (no installer):** `MatroskaBatchFlow-<version>-Windows-x64-Standalone.zip`. Extract the whole ZIP and run `MatroskaBatchFlow.exe`. Settings stay in your Windows user profile, not in the extracted folder.

If you installed the app using the setup executable, run a newer version of the installer to **Update** or the same version to **Reinstall**. Both use the existing program folder and leave local app data alone. In-place downgrades are not supported.

## Development

Follow these instructions to set up the project locally for development and testing.

> [!WARNING]
> The cross-platform Skia target (`net10.0-desktop`) is currently experimental and unsupported. Expect bugs, missing features, and platform-specific issues.

### Prerequisites

These prerequisites are required to build the project:

| Requirement | Notes |
| ------------- | ------- |
| **Windows 11** | Required for WinAppSDK target |
| **[.NET 10 SDK](https://dotnet.microsoft.com/download)** | Required for building and running the application |
| **[mkvpropedit](https://mkvtoolnix.download/)** | Already included in WinAppSDK builds |

[`global.json`](global.json) keeps local builds and CI on the .NET 10 SDK, even when newer major versions are installed.

| Recommended | Notes |
| ------------- | ------- |
| **[Visual Studio 2026 version 18.0 or later](https://visualstudio.microsoft.com/)** | Minimum version for .NET 10 development in Visual Studio |
| **[Uno Platform Extension for Visual Studio](https://platform.uno/docs/articles/getting-started/installation.html)** | Helps with Uno Platform development |

### Installation

1. Clone the repository:

   ```bash
   git clone https://github.com/TimGels/Matroska-Batch-Flow.git
   cd Matroska-Batch-Flow
   ```

2. Restore dependencies:

   ```bash
   dotnet restore
   ```

3. Build and run (see [Development](#development) for detailed instructions)

### Project Structure

The project is organized as follows:

```bash
Matroska-Batch-Flow/
├── src/
│   ├── MatroskaBatchFlow.Core/                 # Core business logic library
│   ├── MatroskaBatchFlow.Console/              # CLI utility (reserved for future use)
│   └── MatroskaBatchFlow.Uno/                  # WinUI 3 / Skia GUI application
└── tests/
    ├── MatroskaBatchFlow.Core.UnitTests/       # Unit tests for core library
    ├── MatroskaBatchFlow.Uno.UnitTests/        # Unit tests for GUI application
    └── MatroskaBatchFlow.Uno.IntegrationTests/ # Integration tests for GUI application
```

| Project | Purpose |
| --------- | --------- |
| **MatroskaBatchFlow.Core** | Cross-platform core library containing the main business logic of the application |
| **MatroskaBatchFlow.Console** | Command-line interface (reserved for future use) |
| **MatroskaBatchFlow.Uno** | The GUI application powered by Uno Platform. Available targets: WinAppSDK (Windows), Skia Desktop (experimental cross-platform) |

### Building

To build the application, choose one of the following methods:

#### Visual Studio (Recommended)

1. Open `MatroskaBatchFlow.sln` in Visual Studio
2. Set `MatroskaBatchFlow.Uno` as the startup project
3. Select the `net10.0-windows10.0.19041` target framework
4. Press <kbd>F5</kbd> to build and run with debugging

#### Command Line

```powershell
# WinAppSDK (Recommended)
dotnet build src/MatroskaBatchFlow.Uno/MatroskaBatchFlow.Uno.csproj -f net10.0-windows10.0.19041

# Skia Desktop (Experimental)
dotnet build src/MatroskaBatchFlow.Uno/MatroskaBatchFlow.Uno.csproj -f net10.0-desktop
```

### Running

```powershell
dotnet run --project src/MatroskaBatchFlow.Uno/MatroskaBatchFlow.Uno.csproj -f net10.0-windows10.0.19041
```

> [!TIP]
> `dotnet run` automatically builds the project if needed.

### Testing

Tests use Microsoft.Testing.Platform with the .NET 10 SDK, selected in `global.json`.

```powershell
# Run all tests
dotnet test

# Run a specific test project. In this example, the core project unit tests.
dotnet test --project tests/MatroskaBatchFlow.Core.UnitTests

# Run a specific test class
dotnet test --filter-class "*BatchConfigurationTests"

# Generate TRX results and Cobertura coverage reports
dotnet test --report-xunit-trx --coverlet --coverlet-output-format cobertura
```

**Testing history across app instances.** The history integration tests start a second .NET process
and use a temporary directory, never your real settings, results, or media. They check that a clear
leaves an open reader's old snapshot intact, cannot bypass another writer's lock, and prevents queued
runs from coming back. They also check that lowering the retention limit asks for confirmation again
if another process adds a run and the number to be removed changes.

Run them on Windows, Linux, or macOS with:

```shell
dotnet test --project tests/MatroskaBatchFlow.Uno.IntegrationTests -p:EnableWindowsTargeting=true --filter-class "*BatchHistoryProcessTests"
```

The MSBuild property allows the SDK to restore the solution's Windows targets; the tests and the second
process run natively on the host OS. These checks cover local filesystems, not network shares or power loss.

**Testing platform-specific behavior.** Some unit tests depend on the operating system, for example
because they read real hidden files and folders. They have the `Category=PlatformSpecific` trait, and CI
runs them on Linux and macOS as well as Windows. Tests that read files with MediaInfo are skipped on
macOS, because the repository bundles MediaInfo only for Windows and Linux. Run them with:

```shell
dotnet test --project tests/MatroskaBatchFlow.Core.UnitTests --filter-trait "Category=PlatformSpecific"
dotnet test --project tests/MatroskaBatchFlow.Uno.UnitTests -p:EnableWindowsTargeting=true --filter-trait "Category=PlatformSpecific"
```

## Contributing

This is a personal project. While I'm open to contributions, whether one is accepted is up to me. I may decline a contribution even if there's nothing wrong with it, for example if it doesn't fit the project's direction, or for any other reason. When that happens, it isn't a judgment of your work.

I work on this project when I have time and motivation, and there may be periods of inactivity. Please be patient and understanding regarding response times and updates.

If you encounter a bug or have a feature suggestion, you're welcome to [open an issue](../../issues), but please ensure it's detailed and actionable. Low-effort submissions (low quality pull requests, vague reports, duplicate issues, feature requests without context) may be closed without action and without further notice.

### AI Usage

**Maintainer:** I use AI coding assistants to support and speed up development, not to replace my own understanding or judgment. I make the final decisions about the project's direction, design, and what gets included.

**Contributors:** While you're welcome to use AI tools, I expect you to:

- Review and understand what you submit, including its context and implications, and be able to explain it.
- Check bug reports yourself before submitting them.
- Only submit content you have the right to contribute under the project's license.

Submissions that don't meet these expectations are treated like other low-effort submissions and may be closed without action.

**The app:** Matroska Batch Flow currently contains no AI features.

This section may change as tools and practices evolve.

## Credits

This project relies on the following tools:

- **[MediaInfo](https://mediaarea.net/en/MediaInfo):** Media file analysis library
- **[MKVToolNix](https://mkvtoolnix.download/):** Matroska tools including `mkvpropedit`
- **[Uno Platform](https://platform.uno/):** Open-source .NET platform for building cross-platform applications
- **[Windows App SDK](https://learn.microsoft.com/windows/apps/windows-app-sdk/):** Modern Windows development platform

## License

This project is licensed under the **GNU General Public License v3.0**. See the [LICENSE](LICENSE) file for details.
