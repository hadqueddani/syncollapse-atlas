# Release engineering

Build with x64 PowerShell 7 and Git for Windows from a clean checkout. Run `scripts/Bootstrap.ps1` or install the SDK in `global.json`. Tools used by the test suite are described in [the lab guide](../validation/UNITY.md). Keep the build checkout private. Test logs, captured screens and example workspaces may include local paths.

## Candidate build

```powershell
.\scripts\New-Guide.ps1 -Check
.\scripts\Release.ps1
```

The build exports the committed tree to a unique directory in `artifacts/Releases`, restores locked packages, builds all nine projects with warnings treated as errors, runs the tests, checks the runtime graph, queries NuGet advisories and publishes a self-contained win-x64 payload. The source ZIP, test log, UI captures and build report stay in that private area. Only the MSI, portable ZIP and checksums are end-user download files. An installed copy of Unity or an existing developer output tree is never copied into the product.

[Check-Privacy.ps1](../scripts/Check-Privacy.ps1) inspects first-party PE debug directories without loading the code. It rejects CodeView records and embedded symbols. It also checks every file in the publish tree and the two outer containers for the build, source and user profile paths in UTF-8 and UTF-16LE, including normalized or escaped separators. Release configuration disables symbols before the first build of all referenced libraries. This avoids stale paths surviving an incremental publish. The check looks for known roots and symbols. It cannot identify arbitrary sensitive content.

When changing a dependency, verify the exact published versions, publisher and license files, update the locks and runtime allowlist, review native and transitive notices, then regenerate the help with `scripts/New-Guide.ps1`. The inventory checks the NuGet content hash used by the publish graph, separately hashes cached package archives and records a per-package audit trail in `licenses/runtime-packages.json`. It flags unexpected packages or changed license expressions. It cannot establish rights for arbitrary upstream code or external media.

## Exercise and deliver

Use an interactive Windows test account with no existing Atlas installation or matching shortcut. This command performs actual per-user installation, repair and removal. It refuses an existing delivery and any related registered installation it detects. Point it at trusted, independently installed tools. The example assumes the [linked Unity test](../validation/UNITY.md) has already run.

```powershell
$converter = (Get-Command ffmpeg.exe).Source
.\scripts\Release.ps1 -VerifyAndDeliver -FFmpeg $converter -CompanionLab 'artifacts\UnityLab\LinkedCheck01'
```

- A first pass exercises **Cancel**, **Install**, **Repair** and **Remove** through the native wizard in the default Windows profile location. This pass avoids writing a real user catalog. The test client runs in a dedicated Windows desktop and never switches the input desktop.
- A second pass installs into a fresh temporary directory on the profile volume and adds a temporary portable marker after checking the entire installed payload. The test launches the real executable twice, checks loaded native modules, withholds one installed document, checks that repair recovers it, verifies every payload hash again and confirms uninstallation and catalog preservation.
- A third pass extracts the portable ZIP, confirms the single root, exact payload and marker, and launches the program twice from there. Deployment checks watch startup, actual module locations, a short idle interval, a responding window, clean exit and local SQLite creation.
- The result goes into `Distribution/<release label>` after package checks. The ready-to-run folder comes from the tested ZIP, checked again before use. The build writes `validation/distribution.json` after creating the final files. Inspect the test counters and integration flags before distributing any build.

The MSI uses [per-user Windows Installer semantics](https://learn.microsoft.com/en-us/windows/win32/msi/installation-context), built-in installer actions and an embedded cabinet made with Windows MakeCab. There are no custom executable actions, scheduled updaters or elevated services. Do not override INSTALLDIR to a second drive. Keep the portable ZIP for alternate locations. The wizard is in English. The application and manuals have English and Spanish versions.

## Before a public release

1. Keep `packaging/release.json`, `Directory.Build.props`, Windows Installer labels, the desktop About screen, documentation and release notes consistent. Use a higher numeric Windows Installer version and a new [ProductCode](https://learn.microsoft.com/en-us/windows/win32/msi/productcode) for a major upgrade. Preserve the UpgradeCode. Do not ship different builds under one release identity. The present RC's numeric MSI version is `1.0.0`.
2. Repeat fresh installs and upgrades on supported Windows versions, rights levels, display scaling, audio devices and representative workloads. Validate the required Git server, credential, LFS and Unity versions. Preserve user data between upgrade tests.
3. Have the publisher review distribution terms, branding, support policy and third-party materials. Sign executable files before packaging, sign the finished installer and regenerate verified checksums after signing. Keep publisher keys outside source and artifacts. This RC is unsigned.
4. Keep source, QA logs, Unity lab projects, developer paths, used Data folders and publisher credentials out of customer downloads. Publish through a controlled channel only after the owner authorizes it. No publishing or activation service is part of these tools.
