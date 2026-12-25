# Suggested Commands

## Prerequisites
Ensure you have:
- .NET 10.0 SDK installed
- Windows 10/11 (for WinAppSDK targets)
- MKVToolNix installed (mkvpropedit is bundled for Windows)

## Building the Projects

`global.json` selects a stable .NET 10 SDK, even when newer major versions are installed. CI uses the same file to install the SDK.

When building Release with `--no-restore`, first run `dotnet restore MatroskaBatchFlow.sln --property:Configuration=Release`. Uno's Debug restore enables DevServer build assets that cause UNOB0019 in optimized builds. The Release graph can retain the DevServer package entry with `IncludeAssets=None`; verify its build targets are not imported rather than requiring the package entry to be absent.

### Build Core Library
```powershell
dotnet build src/MatroskaBatchFlow.Core/MatroskaBatchFlow.Core.csproj
```

### Build Uno GUI Application (Desktop Target)
```powershell
dotnet build src/MatroskaBatchFlow.Uno/MatroskaBatchFlow.Uno.csproj /property:TargetFramework=net10.0-desktop
```

### Build Uno GUI Application (Windows Target)
```powershell
dotnet build src/MatroskaBatchFlow.Uno/MatroskaBatchFlow.Uno.csproj /property:TargetFramework=net10.0-windows10.0.19041
```

### Build Entire Solution
```powershell
dotnet build MatroskaBatchFlow.sln
```

### Build with VS Code Task (Desktop)
Use the configured task: `build-desktop`

## Running the Application

### Run Desktop Application
```powershell
dotnet run --project src/MatroskaBatchFlow.Uno/MatroskaBatchFlow.Uno.csproj -f net10.0-desktop
```

### Run Windows Application
```powershell
dotnet run --project src/MatroskaBatchFlow.Uno/MatroskaBatchFlow.Uno.csproj -f net10.0-windows10.0.19041
```

### Run with Launch Profiles
The application has several launch profiles defined in `launchSettings.json`:
- **WinAppSDK Unpackaged** - Run as unpackaged Windows app
- **WinAppSDK Packaged** - Run as MSIX packaged app
- **Desktop** - Run using Skia Desktop renderer
- **Desktop WSL2** - Run in WSL2 environment (Linux)

## Publishing

### Build the unpackaged Windows release assets

```powershell
.\Publish-Application.ps1 -BuildType Installer
.\Publish-Application.ps1 -BuildType Standalone
```

Use PowerShell 7.3+ on Windows. Both modes use a fresh self-contained x64 publish; only `Installer` needs Inno Setup 6.3+. Each release's `MatroskaBatchFlow-<version>-Windows-x64-Setup.exe` and `MatroskaBatchFlow-<version>-Windows-x64-Standalone.zip` go to `artifacts\installer` and `artifacts\standalone` respectively, unless `-OutputPath` is provided. Keep the existing loose-folder and Store/MSIX modes separate.

Only the unpackaged installer's registered version determines Update, Reinstall, or downgrade refusal. A standalone executable is not an installation record. `Installation.json` in the staging folder labels the current copy for advisory targeting only. Never infer its method from the user's shared settings or a registry entry for another copy.

### Publish Desktop Application
```powershell
dotnet publish src/MatroskaBatchFlow.Uno/MatroskaBatchFlow.Uno.csproj /property:TargetFramework=net10.0-desktop
```

### Publish with VS Code Task
Use the configured task: `publish-desktop`

## Testing

Use the .NET 10 SDK. `global.json` selects Microsoft.Testing.Platform for xUnit v3.
Use MTP arguments instead of VSTest `--filter`, `--logger`, and `--collect`.
Coverage uses `coverlet.MTP`; do not exclude its compile assets with an `IncludeAssets` filter.

### Run All Tests
```powershell
dotnet test
```

### Run Core Tests Only
```powershell
dotnet test --project tests/MatroskaBatchFlow.Core.UnitTests/MatroskaBatchFlow.Core.UnitTests.csproj
```

### Run Uno Tests Only
```powershell
dotnet test --project tests/MatroskaBatchFlow.Uno.UnitTests/MatroskaBatchFlow.Uno.UnitTests.csproj
dotnet test --project tests/MatroskaBatchFlow.Uno.IntegrationTests/MatroskaBatchFlow.Uno.IntegrationTests.csproj
```

### Run Platform-Specific Unit Tests
Tests whose result depends on the OS carry `[Trait("Category", "PlatformSpecific")]`. CI runs only these on Linux and macOS.
```powershell
dotnet test --project tests/MatroskaBatchFlow.Core.UnitTests --filter-trait "Category=PlatformSpecific"
dotnet test --project tests/MatroskaBatchFlow.Uno.UnitTests -p:EnableWindowsTargeting=true --filter-trait "Category=PlatformSpecific"
```

### Run Tests with Coverage
```powershell
dotnet test --report-xunit-trx --coverlet --coverlet-output-format cobertura
```

### Run Specific Test
```powershell
dotnet test --filter-class "*BatchConfigurationTests"
```

## Cleaning

### Clean Build Artifacts
```powershell
dotnet clean
```

### Clean and Rebuild
```powershell
dotnet clean; dotnet build
```

### Deep Clean (Remove bin/obj folders)
```powershell
Get-ChildItem -Recurse -Include bin,obj | Remove-Item -Recurse -Force
```

## Package Management

### Restore NuGet Packages
```powershell
dotnet restore
```

### List Outdated Packages
```powershell
dotnet list package --outdated
```

### Update Package Version (in Directory.Packages.props)
Manually edit `Directory.Packages.props` since Central Package Management is enabled.

## Windows-Specific Utilities

### List Directory Contents
```powershell
Get-ChildItem
# Or shorthand
ls
```

### Find Files
```powershell
Get-ChildItem -Recurse -Filter "*.cs"
```

### Search File Contents (grep equivalent)
```powershell
Select-String -Path "*.cs" -Pattern "BatchConfiguration"
```

### Current Directory
```powershell
Get-Location
# Or shorthand
pwd
```

### Change Directory
```powershell
Set-Location "src/MatroskaBatchFlow.Core"
# Or shorthand
cd src/MatroskaBatchFlow.Core
```

## Git Commands

### Check Status
```powershell
git status
```

### View Changes
```powershell
git diff
```

### Stage Changes
```powershell
git add .
```

### Commit Changes
```powershell
git commit -m "Your commit message"
```

### View Log
```powershell
git log --oneline
```

### Create Branch
```powershell
git checkout -b feature/your-feature-name
```

## Hot Reload (for Development)

### Enable Hot Reload for Desktop
```powershell
$env:DOTNET_MODIFIABLE_ASSEMBLIES = "debug"; dotnet run --project src/MatroskaBatchFlow.Uno/MatroskaBatchFlow.Uno.csproj -f net10.0-desktop
```

## Debugging

### Run with Verbose Logging
```powershell
dotnet build -v detailed
```

### Check .NET SDK Version
```powershell
dotnet --version
```

### List Installed SDKs
```powershell
dotnet --list-sdks
```

### List Installed Runtimes
```powershell
dotnet --list-runtimes
```
