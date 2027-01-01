# CI, packages, and releases

## WebAssembly replay assets

`Broiler.Graphics.WebAssembly` now packs the canonical replay JS, a generated
`replay-manifest.json` containing its package version/protocol/SHA-256, and
transitive browser asset targets. Browser consumers receive the stable
`broiler.graphics.webassembly.js` and `broiler.graphics.replay.json` URLs inside
their own published app/version prefix. No floating global replay URL is needed.

The targets validate the packaged digest and reject an application-owned replay
copy. Remove that old copy when upgrading to this package generation. Managed
startup imports `getProtocolVersion()` and requires `broiler.canvas/1` before
initialization. Bump that protocol on incompatible opcode, arity or interop
changes. Missing exports also fail startup rather than silently rendering with
a mismatched replay stream. This is compatibility checking, not release signing.

The Office W1 package probe tests asset presence in an actual SDK publish,
rejects a corrupt digest and rejects a stale app-owned copy. Its real browser
contract sample also tests an incompatible protocol. Publish the next legitimate
Graphics preview through the existing version resolver before upgrading Writer,
Cell or the future web launcher; local pack defaults are test artifacts only.

The Broiler component repositories use a unified workflow structure and release tooling.
`Directory.Packages.props` centrally manages external and cross-component dependency versions.
Release versions are separate: `eng/Broiler.Packaging.props` supplies defaults, with repository
overrides in `Directory.Build.props`. All packages within this repository share a single version;
each repository advances its own preview sequence.

## Build, test, and pack

Requirements:
- .NET 10 SDK
- Node.js 24 for release scripts
- PowerShell 7 (or Windows PowerShell 5.1+) for packaging and verification
- Bash (Git Bash on Windows) for the test runner script

To build, test, and package locally:

```sh
dotnet build Broiler.Graphics.slnx -c Release
bash ./eng/run-tests.sh Release
node --test eng/resolve-preview-version.test.mjs
pwsh -File eng/pack.ps1
```

Use `Debug` or `Release`; platform-suffixed solution configurations are obsolete.
The test script runs the test suites appropriate to the host platform. Platform-specific suites
(such as Windows Direct2D or Linux) build explicitly because they are excluded from the standard
solution build.

`eng/pack.ps1` enumerates **every packable project** in the solution (including platform providers
excluded from default builds) and builds packages into the target directory (`artifacts` by default).
It validates:
- All 10 packages are generated with matching versions and IDs.
- Package metadata (README.md, icon.png, license expression).
- Inter-package dependency versions within the component.
- Assembly binaries and XML documentation files for IntelliSense.
- Snupkg symbol packages.

Use Windows to pack the complete package set (the Direct2D backend can only be tested there).
The output directory must be empty before packing to prevent publishing stale artifacts; specify
`-Output <directory>` for alternate locations. An optional `-Version 0.1.0-preview.N` parameter stamps
assembly and package versions together.

## Package feeds

All Broiler packages and third-party dependencies are restored directly from **[NuGet.org](https://www.nuget.org)**.
No private registries or authentication tokens are required.

`NuGet.config` explicitly clears inherited machine-wide sources, disabled sources, and source mappings,
mapping all packages (`*`) strictly to `nuget.org`:

```xml
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources>
    <clear />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" protocolVersion="3" />
  </packageSources>
  <disabledPackageSources>
    <clear />
  </disabledPackageSources>
  <packageSourceMapping>
    <clear />
    <packageSource key="nuget.org">
      <package pattern="*" />
    </packageSource>
  </packageSourceMapping>
</configuration>
```

This ensures hermetic, deterministic restores across developer machines and CI agents.
Upstream dependencies (`Broiler.Native.*`, `Broiler.Media.*`, `Broiler.Input.*`, `Broiler.JSeal.*`) are pinned in
`Directory.Packages.props` and resolve directly from NuGet.org.

## CI and Publish pipelines

### Continuous Integration (`ci.yml`)

The CI workflow runs on pushes to `main` and on pull requests:
1. Matrix builds in `Release` configuration on `ubuntu-latest` and `windows-latest`.
2. Runs Node.js unit tests for preview version calculation (`eng/resolve-preview-version.test.mjs`).
3. Runs the test suite via `eng/run-tests.sh Release`, on Linux with a software OpenGL driver and a virtual display.
4. On `windows-latest`, runs `eng/pack.ps1` to produce and validate all 10 packages.
5. Uploads the packages as the `nuget-packages` workflow artifact.

### Nightly runs (`nightly.yml`)

Every night, and whenever somebody starts it by hand, this workflow tests the WebGL layer with new random
input:
1. It asks Chromium again for the answers that the tests have on record.
2. It makes thousands of new sequences of random calls here and in Chromium, with both JavaScript engines and
   both kinds of OpenGL context. If something differs that no rule explains, it fails and uploads the shortened
   sequences as the `webgl-differences-*` workflow artifacts. The
   [README of the scripts](../src/tests/Broiler.Graphics.WebGL.JSeal.Tests/Scripts/README.md) says how to
   repeat one of them.
3. It gives hundreds of thousands of random shaders to the front end, to a software driver and to Chromium. It
   fails if one of them crashes something, takes too long, or gives another result than it should, and uploads
   the shortened shaders as the `shader-findings-*` workflow artifacts. Those named `driver-*` crash the
   compiler that the software driver uses, and do not make it fail. Those named `unsure-*` are what Chromium had
   to judge. The
   [README of the random shaders](../src/tests/Broiler.Graphics.WebGL.Glsl.Tests/Fuzzing/README.md) has the
   rest.

### Publishing (`publish.yml`)

Releases are published exclusively to **NuGet.org**.

The workflow is triggered either:
- Manually via `workflow_dispatch` with optional inputs:
  - `version-suffix`: Explicit preview version suffix (e.g., `preview.7`). If empty, the next unused preview number is chosen automatically.
- Automatically by pushing a version tag (e.g., `git tag v0.1.0-preview.7 && git push origin v0.1.0-preview.7`), which publishes to NuGet.org.

Every run pushes; there is no dry-run mode. The no-push pack dry run is CI: every push and
pull request packs every package and verifies a fresh consumer restore from NuGet.org.

The publication workflow executes in four stages:

1. **Resolve version**:
   `eng/resolve-preview-version.mjs` inspects NuGet.org's PackageBaseAddress flat container for all 10 shipping packages, identifies already published preview versions, and determines the next available preview version.
   If pushing via a tag, the tag version is verified against the release line and must be unused.

2. **Validate and pack**:
   Calls `ci.yml` with the resolved version to build, test, and pack all packages.

3. **Verify consumer restore**:
   Runs `eng/verify-feed.ps1 -Target nuget` on the packaged artifacts.
   This creates an isolated test consumer project and NuGet cache to verify that every package and all its transitive dependencies can be restored successfully from the staged release and NuGet.org before uploading.

4. **Push to NuGet.org**:
   Pushes all `.nupkg` and `.snupkg` symbol packages to NuGet.org:
   ```sh
   dotnet nuget push 'artifacts/*.nupkg' --source https://api.nuget.org/v3/index.json --api-key "$NUGET_API_KEY"
   ```
   Publishing requires the repository secret `NUGET_TOKEN` (or `NUGET_API_KEY`).

### Local verification

Developers can run the same package and feed verification locally:

```powershell
pwsh -File eng/pack.ps1 -Output artifacts
pwsh -File eng/verify-feed.ps1 -Target nuget -Packages artifacts
```
