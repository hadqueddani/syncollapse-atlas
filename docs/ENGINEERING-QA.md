# Project engineering | Test and evaluation record

**SYNCOLLAPSE Atlas 1.2.0-rc.1 for Windows x64 · 21 December 2026**

Read the [acceptance matrix](ACCEPTANCE.md#project-engineering-acceptance-matrix), [design](../ARCHITECTURE.md), [work log](ENGINEERING-LOG.md), [formats, calculations and controls](ENGINEERING-FORMATS.md), [English guide](ENGINEERING.md) and [Spanish guide](INGENIERIA.md). Work started from `1a05550` on a separate local branch. Tests that change Unity content operate on generated projects or isolated copies of Signal Harbor.

## Real Unity output

Unity 6000.3.8f1, Windows x64, built-in pipeline. [Release captures](../validation/engineering/reports) include all three clean player builds and one incremental build. These are measurements for the demo workload.

| Player | Output in bytes | Change from original |
| --- | ---: | ---: |
| Release, before importer edits | 100,401,214 | baseline |
| Release, after edits | 89,756,910 | −10,644,304 (−10.60%) |
| Release, after undo | 100,401,214 | 0 |
| Incremental Release, packed section unavailable | 100,401,214 | 0 |
| Development, Station | 156,836,940 | separate baseline |
| Development, Station, after edits | 146,192,636 | −10,644,304 (−6.79%) |

The clean Release comparison reports packed changes of 10,485,676 B for Tidal chart, 158,136 B for the grid and 480 B for the bell. The 12 B remainder stays unattributed. The incremental player returned 146 physical files and zero packed entries despite `DetailedBuildReport`. Atlas labels that case partial. Use the explicit clean-build option to try to obtain fresh details. Clean builds cost additional time.

The disposable project had a local Git history. A verified 506,020 B backup covered three sources and their sidecars. The test changed the chart limit from 4096 to 2048, RGBA32 to DXT5, model mesh compression from Off to Medium and audio from 48 to 32 kHz. Only three sidecars changed. Reimport preserved source hashes, GUIDs and direct references with zero reported import errors. We reconciled the receipt, restored the bell individually and restored the two remaining targets. Git returned to a clean state. Matching output sizes do not establish bitwise-identical builds or equivalent image or sound quality. Use a separate full backup before changing a real project.

[Signal Harbor](../samples/Signal%20Harbor/README.md) ships with nine captures. The sample includes a 13-sample Editor session, two 15-sample development-player sessions, a 14-sample Play Mode scene transition with three inventories, a Windows importer inventory, three development builds and a local AssetBundle manifest export. Measurements come from a purpose-built scene. Profiler object sizes include Unity overhead. Compare memory on the intended hardware under a repeatable workload. A modeled GPU change cannot establish a measured VRAM reduction.

The linked package check detected 26 assets, 40 links and nine packages with no failed imports. A separate project import with no Atlas package rendered both scenes with 190 and 192 renderers and zero missing scripts. The lab exercised Editor export, opt-in post-build reporting, Play Mode, a real development player, explicit batch rebuilds, actual importers and undo. Addressables input was tested with a versioned synthetic layout. Production Addressables content, older Editors and non-Windows players still require independent tests.

## Large project exercise

[Measurements](../validation/engineering/native-final.json) at `82c72fe`, Windows 11 Pro build 26200, .NET runtime 10.0.16, SDK 10.0.405 and 12 logical processors. A native Win32 Avalonia window ran at 1420 × 900 and 100% scaling on an isolated desktop. Reproduce with `./scripts/Benchmark-Engineering.ps1` after a locked restore. The script opts into the full synthetic corpus. It writes a new JSON under `artifacts/Measurements`.

The index covered 201,119 files. Two synthetic reports contained 100,000 packed entries each, 46,078,557 B combined. The run saw 5,883 changes, 1,010 objects, 16,933 findings and 9 realized rows at the check. The comparison reuses decoded data. The incremental scan follows a one-file change. Recommendation times include rescanning and diagnostics.

| Operation | Wall ms | Process CPU ms | Peak working set MiB¹ | Probes | p95 ms | Max ms |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| scan rebuild | 41025.5 | 139734.4 | 226.36 | 868 | 0.40 | 52.80 |
| scan incremental | 1352.8 | 2046.9 | 233.61 | 29 | 2.58 | 34.94 |
| import and display A | 2866.9 | 4187.5 | 317.77 | 61 | 0.35 | 0.72 |
| import and display B | 2206.0 | 2500.0 | 404.69 | 47 | 0.36 | 0.62 |
| compare including baseline resolution | 84.9 | 93.8 | 404.69 | 2 | 33.42 | 33.42 |
| estimates including scan | 3820.0 | 8625.0 | 448.41 | 81 | 0.33 | 6.70 |
| recommendations including scan and diagnostics | 4258.1 | 5703.1 | 509.29 | 90 | 0.50 | 5.31 |
| filter and display | 213.7 | 31.2 | 509.29 | 5 | 33.40 | 33.40 |
| repeat recommendations | 3470.9 | 4015.6 | 520.68 | 74 | 0.45 | 2.38 |

¹ Running process peak, including the test host and native components. CPU time accumulates across cores. The independent thread requests WM_NULL roughly every 35 ms with a 1,500 ms timeout. All 1,257 probes returned. The largest delay was 52.8 ms. There were zero reported errors. Short operations have few samples, especially the comparison with two. This measures message processing. Frame rate, disk cache conditions, physical memory headroom and full interaction latency can differ on another machine.

Earlier [baseline](../validation/engineering/native-baseline.json) and [reuse](../validation/engineering/native-reuse.json) runs informed improvements to YAML hash reuse, duplicate grouping and the materialized build views. The first large run took 51.395 s for the first analysis and reached 891,691,008 B. Corpus details, project revisions, filesystem caches and background load can vary. These are individual observations.

## Automated and visual coverage

The full working-tree Release run passed 240 tests with the included media tools and an authentic Unity companion fixture. A separate compatibility check also passed three tests against the previous sample. After the compact layout adjustment, all five focused workflow, contrast and DPI tests passed. The clean exported source is separately tested during packaging.

| Scope | Main test files under [tests/Atlas.Tests](../tests/Atlas.Tests) |
| --- | --- |
| E01–E05 | EngineeringBuildTests, EngineeringWindowTests, EngineeringSignalHarborTests, EngineeringRebuildTests |
| E06–E08 | EngineeringMemoryMathTests, EngineeringMemoryTests, EngineeringMemoryWindowTests |
| E09–E14 | EngineeringRuleTests, EngineeringSmartWindowTests, EngineeringGitWindowTests, EngineeringExecutionTests, EngineeringReceiptTests, EngineeringRegressionTests |
| E15 and interaction | EngineeringReportTests, EngineeringDpiTests, EngineeringNativeTests |

Regression cases include duplicate accounting, incomplete and damaged observations, identity changes, unknown formats, RGBA32 at 4096² and 2048² without mips (64 and 16 MiB), block rounding, interrupted writes, locked inputs, stale metadata, conflicting actions, rollback and SQLite upgrade. Existing functionality remains under the original full-suite checks.

- Avalonia rendered 42 workflow states and 36 layout combinations across the three main pages. English dark and Spanish light at 1366 × 768 (100%), 1920 × 1080 (100%, 125%, 150%, 200%) and 2560 × 1440 (200%). DPI is simulated with the actual Avalonia view and renderer in the headless test harness. The native benchmark separately uses a real Windows window.
- We inspected empty, malformed input, synthetic, selected, comparison, narrow, profile, history and recovery views. The initial compact layout left too little space before scrolling. The tests now require at least 65 logical pixels of table visible within the viewport. They also check realized controls, accessible names, clipping, placeholder opacity and 50 text/background pairs (minimum observed 4.72 to 1). Physical multi-monitor transitions, screen-reader experience and all third-party system themes remain unverified.
- Generated 54 masked exports covering nine topics, three formats and two languages. Inspected offline HTML at desktop and compact widths. The HTML includes local chart summaries and accessible table scrolling. Export aliases can still expose timing or configuration clues.
- The installation self-test copies Signal Harbor to temporary storage, loads nine captures, compares development players, reads a session, estimates memory, simulates a texture scenario, builds a one-file plan and generates HTML. It also exercises Git and three bundled media conversions. It never applies the plan to the installed sample.

## Distribution and evaluation limits

No additional third-party package was introduced. The 38 external desktop lock entries retained their resolved versions and content hashes from `1a05550`. Runtime distribution is checked against the retained [third-party notices](../THIRD-PARTY-NOTICES.md), package allowlist, local tool hashes and packaging rules. Review third-party obligations for the intended distribution and territories. A successful package scan cannot certify absence of all vulnerabilities.

Use `./scripts/VerifyCompanion.ps1 -Label NewLab -Linked` with a new label and the supported local Unity installation. From a clean checkout use `./scripts/Release.ps1 -CompanionLab (Resolve-Path artifacts/UnityLab/NewLab).Path -VerifyAndDeliver` for an unused version. This builds an exported Git tree, restores locked dependencies, checks the guide, runs the suite, audits packages, checks runtime and privacy, and tests the installer and portable ZIP. Only run the installer exercise on a machine without another installed copy. Retain the [1.1 verification record](../validation/distribution-1.1.json).

Windows 10, macOS, Linux, additional graphics backends, custom asset processors, localized operating systems and arbitrarily large third-party reports require further qualification. Atlas does not decode proprietary raw Memory Profiler snapshots or infer dynamic asset liveness. Unsupported schemas, unknown values and missing counters stay explicit. Never clear the companion transaction directory during recovery.

## Verified Windows candidate

The [release evidence](../validation/distribution-1.2.json) identifies source `16665db3cebd4299a47b5aba0f8e892b326e9a3bdcadb4b4359943e79ae861a1`. The subsequent validation commit holds reports and the optional upgrade test. No binaries changed after the release export. The Release solution compiled with zero warnings and zero errors. **All 240 cases passed** across 173 methods with the media tools and Unity fixture enabled. No failures or skips. The [grouped test report](../validation/engineering/tests.json) retains the raw TRX digest without local paths. Release testing used Git archive, a locked restore and a self-contained win-x64 publish.

| Artifact in `Distribution/1.2.0-rc.1` | Bytes | SHA-256 |
| --- | ---: | --- |
| `SYNCOLLAPSE-Atlas-1.2.0-rc.1-win-x64.msi` | 131,182,592 | `1ff4a8c112845f45b566f8e06125f4e2f09c5d02c267bd679250b2ddfb821204` |
| `SYNCOLLAPSE-Atlas-1.2.0-rc.1-win-x64-portable.zip` | 133,853,740 | `48bfa6165a8b68867531f55b905c0bf6587c9dfdf6e42861ff90950cb5f49f49` |

Both packages are local. The executable and installer have no Authenticode signature. Verify `SHA256SUMS.txt` before using the package. The unpacked app is `Portable/SYNCOLLAPSE Atlas/Atlas.Desktop.exe`. Its product version includes the source revision. Code, tags, assets and packages were not published. The previous release's MSI, ZIP and checksum manifest still match the earlier records.

The first attempt stopped because the old privacy gate expected nine application assemblies. We checked the ten product projects, added an explicit inventory by name and location and confirmed rejection of a missing library, a substituted name and a nested duplicate. The successful run checked 430 files and two containers, ten first-party debug directories and zero known private build-path matches. The runtime review matched 24 allowlisted packages, 16 bundled tools and libraries, and inspected 32 native files. NuGet reported no known vulnerabilities in the direct and transitive query at the time of testing.

### Installation and upgrade

- Two per-user Windows Installer wizard runs covered cancellation, installation, file verification, repair and removal. The default location and isolated location checks both found the expected 430 files. Each MSI sequence logged two 2911 cleanup diagnostics for the rollback directory. The verifier confirmed that directory was already absent. The isolated launch kept the user catalog after removal. The installed window appeared after 1,574 and 1,501 ms. Portable launches took 1,969 and 1,432 ms. These four observations are specific to the host.
- The [clean Windows test](../validation/engineering/clean-windows.json) used Windows 11 Sandbox build 26100 with 3,072 MiB, networking and vGPU disabled. It detected no external developer tools or global .NET installation. Both packages loaded their own .NET, SQLite, SkiaSharp and HarfBuzzSharp, opened responsive windows, created catalogs, closed cleanly and processed nine demo captures. Both also performed verified software WebP, FLAC and H.264 conversions. Bundled Git committed and pushed to an isolated bare repository inside the guest. The MSI was removed and the guest discarded.
- A [second fresh guest](../validation/engineering/upgrade-windows.json) installed and opened the hash-checked 1.1.0-rc.1 MSI. The harness populated a synthetic record for an independent sample copy after the app closed, then installed the new MSI and started Atlas again. The old registration was removed. The active project, favorite, tags, Spanish, light theme and 73/101 MiB limits survived. Both SQLite databases returned `ok` from `PRAGMA quick_check`. The engineering store was version 2. The project and settings remained after uninstall. All sandbox exercises run under the guest system account on a noninteractive desktop. They complement the ordinary-user wizard checks.
- We [repeated the clean install](../validation/engineering/clean-windows-repeat.json) with the final harness and the upgrade switch disabled. The full result including hashes matched the first run after excluding timestamps.

To reproduce in disposable Windows Sandbox guests with the original local packages available, run these commands from PowerShell 7. The upgrade mode requires the matching previous MSI in `Distribution/1.1.0-rc.1`.

```powershell
./scripts/Test-CleanWindows.ps1 -Packages Distribution/1.2.0-rc.1
./scripts/Test-CleanWindows.ps1 -Packages Distribution/1.2.0-rc.1 -UpgradeFrom11
```

### Testing the files actually delivered

Unity loaded the companion from two fresh copies of the distributed Extras folder. Both the [embedded](../validation/engineering/companion-embedded.json) and [UPM file reference](../validation/engineering/companion-linked.json) modes exported the expected 26 assets with 40 direct links, nine packages, and zero failed imports. The [AssetOptimizer round trip](../validation/engineering/unity-media.json) verified the shipped optimizer assembly by hash and compared 83 files. Only Tide.png changed in the Unity copy. Its size fell from 74,626 B to 33,255 B with identical decoded pixels. The recovery copy matched. Audio was exported separately with the source preserved. Reimport retained the sidecars and graph. These checks establish regression coverage of the earlier media workflow in addition to the importer tests above.

```powershell
$app = 'Distribution/1.2.0-rc.1/Portable/SYNCOLLAPSE Atlas'
./scripts/VerifyCompanion.ps1 -Label EmbeddedCheck -DeployedExtras "$app/Extras"
./scripts/Verify-UnityMedia.ps1 -Label MediaCheck -Application $app
```

Use a new test label each time. Only the project copies under `artifacts/UnityLab` are changed.
