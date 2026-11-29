# Microsoft Store Package Identity

- Store builds are selected by `UapAppxPackageBuildMode=StoreUpload`. Keep the Store-only signing/package properties inside that condition.
- Preserve the SDK's implicit `Package.appxmanifest` item for ordinary and sideload builds. For StoreUpload, remove that item and include `Package.Store.appxmanifest`; explicitly including the default manifest caused a circular Uno Resizetizer target in the Skia Desktop build.
- Keep the Store manifest version aligned with `PackageVersion` and `AssemblyVersion` when releasing. Validate both the WinAppSDK Store package and the Skia Desktop target after changing manifest item selection.

See `src/MatroskaBatchFlow.Uno/MatroskaBatchFlow.Uno.csproj`, `src/MatroskaBatchFlow.Uno/Package.Store.appxmanifest`, and `.github/copilot-instructions.md`.