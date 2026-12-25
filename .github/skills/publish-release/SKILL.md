---
name: publish-release
description: Publish a new Matroska Batch Flow version end to end. Covers the version bump PR, installer, standalone and Store builds, the GitHub release, the website version PR, Microsoft Store submission and storeVersions.json. Use when asked to make, cut or publish a release or new version.
---

# Release Matroska Batch Flow

A release touches two repositories: this app repo and the website (`TimGels/matroskabatchflow.com`). Do the steps in order. Commit as the user's GitHub identity and work on `type/name` branches from `main`.

## 1. Decide the version

- Compare `main` with the last tag: `git log --oneline v<last>..origin/main`.
- New features mean a minor bump (`0.15.0` → `0.16.0`). Fixes only mean a patch bump. Text-only fixes can wait for the next real change.
- Releases are currently previews (`preview` channel, GitHub prerelease).
- Don't publish a new Store build while the previous one is still in certification. A new submission replaces it and restarts review.

## 2. Bump the version

Open a `chore(release): bump version to <version>` PR from a `release/<version>` branch. It changes exactly these values (see #144 and #156):

| File | Value |
|---|---|
| `src/MatroskaBatchFlow.Uno/MatroskaBatchFlow.Uno.csproj` | `<PackageVersion>` (`0.16.0`) and `<AssemblyVersion>` (`0.16.0.0`) |
| `src/MatroskaBatchFlow.Uno/Package.appxmanifest` | `Identity Version` (`0.16.0.0`) |
| `src/MatroskaBatchFlow.Uno/Package.Store.appxmanifest` | `Identity Version` (`0.16.0.0`) |

`ApplicationDisplayVersion` follows `PackageVersion`. Debug builds report `0.0.0.0`, so verify the version with a Release build. Wait for the PR build to pass, then merge it.

## 3. Build the release files

Build from a clean checkout of the merged `main` commit, for example a temporary worktree, so local changes can't leak into the release.

```powershell
.\Publish-Application.ps1 -BuildType Installer    # artifacts\installer\MatroskaBatchFlow-<version>-Windows-x64-Setup.exe
.\Publish-Application.ps1 -BuildType Standalone   # artifacts\standalone\MatroskaBatchFlow-<version>-Windows-x64-Standalone.zip
.\Publish-Application.ps1 -BuildType Store        # ...\bin\x64\Release\net10.0-windows10.0.19041\win-x64\AppPackages\*\MatroskaBatchFlow.Uno_<version>.0_x64.msix
```

- `global.json` requires a .NET 10 SDK. If `dotnet` reports "A compatible .NET SDK was not found", install it rather than editing `global.json`.
- Check the standalone build starts and reports the new version. Don't run the installer over the user's own installation without asking.
- The Store `.msix` is unsigned on purpose. Partner Center signs it.

## 4. Publish the GitHub release

Create tag `v<version>` on the merged `main` commit. The title is just the version, for example `0.16.0`. Mark it as a prerelease while the app is in preview. Upload `Setup.exe` and `Standalone.zip`, not the `.msix`.

Release notes follow the previous releases:

```markdown
## Highlights
<One plain-language paragraph about what users will notice.>

## What's Changed
<GitHub's generated PR list>

**Full Changelog**: https://github.com/TimGels/Matroska-Batch-Flow/compare/v<previous>...v<version>
```

Create a draft with `gh release create v<version> --draft --prerelease --generate-notes`, write the Highlights, check that the uploaded files' SHA-256 digests match the local builds, then publish with `gh release edit v<version> --draft=false`.

## 5. Merge the website version PR

Publishing the release runs `.github/workflows/notify-website.yml`, which makes the website open a bot PR titled `chore: update latest version to v<version>`. It updates `releaseCatalog.json`, `releaseTags.json` and `version.ts`.

- No CI runs on bot PRs. Check it out in a temporary worktree and run `npm ci`, `npm test` and `npm run build`.
- Check the built `dist/updates/v1.json` and `dist/advisories/v1.json` list the new version on the right channel.
- Merge with a merge commit, like earlier version PRs.
- After GitHub Pages deploys, fetch the live `https://matroskabatchflow.com/updates/v1.json` and `/advisories/v1.json` and confirm the new version is first.

## 6. Submit to the Microsoft Store

The user uploads the package in Partner Center. Agents can't.

- Copy the `.msix` to a short path such as `Downloads` first. From a long path, Partner Center can receive the Windows 8.3 short name (`MATROS~1.MSI`) and reject it as an unknown package type.
- Write plain-text notes for **What's new in this version**: what Store users will notice, without PR numbers or build fixes.

## 7. After Store certification

When the version is live in the Store, add it to `src/config/storeVersions.json` on the website in a separate PR. Only then does the critical advisory feed list a `microsoftStore`/`msix` target, so Store users can be recommended that version. The regular update feed never lists Store targets.
