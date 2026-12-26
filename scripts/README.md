# Scripts Reference

Build, CI/CD, and developer tooling scripts for the InfiniFrame repository.

## Build and Development

| Script                       | Description                                                                                                                                                  |
|------------------------------|--------------------------------------------------------------------------------------------------------------------------------------------------------------|
| `clean.ps1`                  | Cleans all `bin/` and `obj/` directories plus native build artifacts. Use `-KillProcesses` to stop dotnet/MSBuild/node processes first.                      |
| `js-buildfrontend.mjs`       | Node.js build orchestrator for JS frontends. Serializes pnpm installs, tracks build inputs and reuses up-to-date bundles.                           |
| `js-updatedependencies.ps1`  | Updates the pnpm catalog and shared lockfile. Supports `-WhatIf`, `-IncludeMajor` and `-AuditFix`. |
| `clion-linux-environment.sh` | Provisions a full Linux dev environment for CLion: .NET SDKs 10/11, Node.js 26, CMake, GCC 13, Clang/libc++, GDB, and GTK/WebKit dependencies.              |
| `nuget-install.sh`           | Cross-platform NuGet CLI installer. Uses PowerShell on Windows/WSL, mono on Linux/macOS.                                                                     |

## Versioning and Packaging

| Script                          | Description                                                                                           |
|---------------------------------|-------------------------------------------------------------------------------------------------------|
| `validate_package_id_prefix.py` | CI gate that ensures all `<PackageId>` values start with the required prefix (default: `InfiniLore`). |

## CI/CD

| Script                         | Description                                                                                                                                  |
|--------------------------------|----------------------------------------------------------------------------------------------------------------------------------------------|
| `coverage_report.py`           | Aggregates TypeScript, C#, and Python coverage data, generates badge JSON, posts PR comments with coverage tables.                           |
| `update_native_vendor_deps.py` | Updates vendored native (C/C++) dependencies from GitHub releases. Reads `native-vendor-deps.json` manifest. Supports `--check-only` for CI. |

## JavaScript dependencies

Use Node.js 26 for the full workspace. The root `package.json` pins pnpm. From the repository root, install the pinned version if needed and restore the workspace with

```sh
npm install --global "$(node -p "require('./package.json').packageManager")"
pnpm install --frozen-lockfile
```

All eight projects reference the default catalog in `pnpm-workspace.yaml` through `"catalog:"`.
To change a version, edit the catalog and run `pnpm install` from the root. Commit the workspace file and `pnpm-lock.yaml` together.
Keep transitive overrides and version-specific build script permissions in the workspace file.
Check new install scripts before changing `onlyBuiltDependencies`.

Run `./scripts/js-updatedependencies.ps1 -WhatIf` to preview bulk updates. Remove `-WhatIf` to update within the declared ranges.
Use `-IncludeMajor` to include major releases, keeping TypeScript on 6.0 until Angular and vue-tsc support the next version.
Use `-AuditFix` to apply pnpm audit overrides and refresh the lockfile.

CI validates the catalog references and performs a frozen install. To build the automation apps locally, generate the shared components first.

```sh
pnpm --filter infiniframe.automationtesting.webapp run build
pnpm --filter './tests/InfiniAutomationTests.WebApp.*' run build
pnpm --filter 'infiniframe.example.*' run build
```

## Release versions

The release workflow bumps only `<Version>` in `src/Directory.Build.props`. The tag is `v<Version>`.

| Component | Version policy |
|-----------|----------------|
| NuGet packages | All projects in `InfiniFrame.GitHubActions.Release.slnf` use the release version for package filenames, nuspec versions and dependencies on other packages in the solution filter. |
| Native bridge | CMake reads the numeric part from the props file. Each native build writes the full version, including any prerelease suffix, to `InfiniFrame.Native.version` alongside its binaries. The ABI and messaging protocol have separate compatibility versions. |
| JS projects | The docs, build tooling, examples and automation apps keep independent project versions. The generated JS ships through the versioned NuGet package. |

Run `python3 -m scripts.validate_release` from the repository root to check the source metadata without writing files.

For the 0.100.0 rehearsal, run **CI: Release** on `core` with `version_bump=custom`, `custom_version=0.100.0` and `dry_run=true`.
The workflow passes the bumped props file to each build and packaging job as an artifact.
It checks the packages before upload and skips the commit, tags, GitHub release, package pushes and docs deployment.

To repeat the package checks in a checkout with the bumped props file, the packed release and all six native builds, run

```bash
python3 -m scripts.validate_release --version 0.100.0 --tag v0.100.0 \
  --packages ./release --native-root src/InfiniFrame.NativeBridge/artifacts/native
```

Omit `--native-root` for a local metadata check when only one platform is available.
CI always checks the six version files and compares the packaged runtime files byte for byte with the native builds.

## Debugging

| Script             | Description                                                                                                                               |
|--------------------|-------------------------------------------------------------------------------------------------------------------------------------------|
| `lsan-dotnet.supp` | AddressSanitizer/LeakSanitizer suppression file for .NET runtime leaks. Suppresses known leaks from `libcoreclr.so`, `libcrypto.so`, etc. |

## Usage

Most scripts can be run directly from the repository root:

```bash
# PowerShell scripts
./scripts/clean.ps1 -KillProcesses

# Node.js scripts (called by MSBuild, not directly)
# See InfiniFrame.Js.csproj for the frontend build invocation
```
