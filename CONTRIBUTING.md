# Contributing

Install the SDK selected in `global.json`, the .NET 10 and 11 runtimes, PowerShell 7 and Python 3. Set `KEELMATRIX_NO_TELEMETRY=1` and run `pwsh ./build/validate.ps1` from the repository root. For a development checkout without a root `icon.png`, run `pwsh ./build/validate.ps1 -PreBrand`. It produces engineering artifacts only.

Every push to `main` runs shipping validation on Windows x64, Linux x64 and macOS arm64. Each runner audits the locked dependencies against NuGet.org, tests both library assets on .NET 10 and 11, inspects the package and symbols, and installs the package in a clean consumer. NuGet audit warnings fail the restore.

Keep public API changes in the source and API baseline together. Requalify the strict admission corpus, conversion values, lifetime, deadlines and notices when updating NIH, Jint or Acornima. The unchanged JavaScript distribution must match the hash in the shipping project. Update the dependency inventory and lock files together.

For a release, the tag, evaluated package version, dated changelog heading (`## [x.y.z] - YYYY-MM-DD`) and install examples must agree. For 0.1.0, put a single `### Added` heading and one flat unordered list of descriptive items in the release entry. Use ordinary Markdown. Raw HTML is limited to comments, and front matter is unsupported.

Keep the unreleased badge, development notice and `## Installation (Coming Soon)` heading in the root README through first-release review. The project README in `src/KeelMatrix.Ucum/` supplies the NuGet package and uses `## Install`. After the candidate is accepted, remove the badge and notice, restore `## Install` in the root README and check the install command and links. Commit and push these changes together with the finalized `CHANGELOG.md`.

Before tagging 0.1.0, run `pwsh ./build/validate.ps1 -ReleaseTag v0.1.0`. The tag workflow repeats this check on the tagged source and packaged README. Obtain independent verification, green CI and release authorization for the exact finalization commit. If first publication is postponed or fails, check NuGet.org and restore the markers on `main` if the package is still unpublished.

In both READMEs, reserve one top-level installation section for shell examples. Put explanatory prose in another section. Write each example as a top-level fenced block labeled `shell`, `sh`, `bash` or `powershell`. The same command and version rules apply to every shell example that names this package anywhere in either README.

Each nonblank line in an install example must be one complete .NET SDK command. Use `dotnet add [PROJECT] package` or `dotnet package add` with the package ID and a literal version (`--version VERSION`, `-v VERSION` or `ID@VERSION`). An optional `--project PATH` takes a simple unquoted path when there is no positional project. The `powershell` label uses this same SDK syntax.

Submit changes with the affected tests and examples. Report security issues privately. [Security policy](https://github.com/KeelMatrix/Ucum/blob/main/SECURITY.md)
