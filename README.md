# SYNCOLLAPSE Atlas

Manage Unity projects on Windows without opening the editor. Trace asset dependencies, find duplicates, optimize media and 3D models, and create verified backups. Atlas runs locally without a login. The interface and offline guides are available in English and Spanish.

## [1.3.0 Preview 1 · Windows x64](https://github.com/hadqueddani/syncollapse-atlas/releases/tag/v1.3.0-preview.1)

**[MSI installer](https://github.com/hadqueddani/syncollapse-atlas/releases/download/v1.3.0-preview.1/SYNCOLLAPSE-Atlas-1.3.0-preview.1-win-x64.msi)** · **[Portable ZIP](https://github.com/hadqueddani/syncollapse-atlas/releases/download/v1.3.0-preview.1/SYNCOLLAPSE-Atlas-1.3.0-preview.1-win-x64-portable.zip)** · [Unity Companion (.tgz)](https://github.com/hadqueddani/syncollapse-atlas/releases/download/v1.3.0-preview.1/SYNCOLLAPSE-Atlas-Companion-1.3.0-preview.1.tgz) · [SHA-256 checksums](https://github.com/hadqueddani/syncollapse-atlas/releases/download/v1.3.0-preview.1/SHA256SUMS.txt)

This is an **unsigned pre-release**. Windows may show an unknown publisher warning. Close Atlas and back up your workspace before upgrading. Choose one Windows download. The optional Companion adds Unity Editor snapshots, build information and Play Mode recording.

[Installation](docs/INSTALL.md) · [English guide](docs/USER_GUIDE.md) · [Guía en español](docs/GUIA.md) · [Release notes](CHANGELOG.md) · [Privacy](docs/PRIVACY.md)

This preview adds Performance Analyzer, Asset Intelligence, Project Diff, Automation and Mesh Optimizer. Try the Signal Harbor walkthrough in [English](docs/ADVANCED.md) or [Spanish](docs/AVANZADO.md). See the [format reference](docs/ADVANCED-FORMATS.md), [test results](validation/AUDIT-WORKLOG.md), [informe de evaluación](validation/advanced/INFORME.md) and [39 screenshots](validation/advanced/GALERIA.md).

![First launch with the original Signal Harbor project](validation/first-use.png)

## Run the application

[Verify the checksum](docs/INSTALL.md#check-your-download), then run the MSI to install Atlas for your account or extract the entire portable ZIP and open `Atlas.Desktop.exe`. Keep the libraries and content directories with the executable. Both packages include .NET, FFmpeg, FFprobe, CPU codecs, MeshKit, a Git fallback and source archives for the standalone tools. We tested these packages on Windows 11 x64. Windows 10 validation is pending.

For Unity integration, save the [Companion archive](https://github.com/hadqueddani/syncollapse-atlas/releases/download/v1.3.0-preview.1/SYNCOLLAPSE-Atlas-Companion-1.3.0-preview.1.tgz) in a stable folder. In Unity Package Manager choose **Install package from tarball** and select the `.tgz` file. See the [Companion guide](packages/com.syncollapse.atlas/README.md) for recording and import options.

Choose **Create demo copy** for an independent working copy of Signal Harbor. Inspect **North Light.prefab**, follow its audio and material dependencies and compare the two identical images in **Diagnostics → Duplicates**. Try a backup to a separate folder and restore it under a new name. The sample requires no account, Git service or Unity installation for these operations.

Use **Add project** for an existing local folder, or **Find projects** to inspect a parent directory. Select **Scan** to populate file views. The active project selector, global search, inspector and status line follow the current context. **Ctrl+K** opens commands. **F1** opens the offline manual. To change languages choose **Settings → Language → Español → Save**.

For an engineering walkthrough, open the demo copy and choose **Build Analyzer → Load Signal Harbor reports**. Select the Station development build and its optimized counterpart. Inspect `Tidal chart.png`, compare the packed and player changes, then estimate its GPU payload in **Memory Analyzer**. Try a virtual change. In **Smart Optimization**, run Balanced, mark a suggestion and review its impact before considering an action. Use Ctrl+Shift+1, 2 and 3 to jump between the three views.

Press **Ctrl+Shift+T** to switch tool groups. Open the Marker Run development recording under **Performance**, inspect the Route0.json event and follow the marker prefab in **Asset Intelligence**. Compare the demo with the included 1.2 copy in **Project Diff**. Try the disabled examples under `Atlas Rules` in **Automation** using simulation. In **3D models** inspect `Breakwater.obj` and preview a reduction before exporting to a new folder. **Ctrl+Shift+4** through **8** open these workspaces directly. For new recordings use the separate companion tarball or the package folder included with Atlas.

Select **AssetOptimizer** in the navigation rail to import a directory or scan the active project. Pick a recipe, review the output and compare verified results. Start with **External folder**. [Instructions](docs/ASSETOPTIMIZER.md) · [Instrucciones](docs/OPTIMIZADOR.md) · [Benchmarks](validation/QA.md#media-measurements) · [Workspace](validation/assetoptimizer.png)

## Capabilities and safety

| Area | Behavior |
| --- | --- |
| Projects and Assets | Bounded discovery, exact editor matching, favorites, tags, reversible archive, reviewed rename, verified duplicate, tree and paged list/grid, media and text previews, paths, metadata and GUIDs |
| AssetOptimizer | Local queue, media inspection, Unity-aware protections, image and waveform comparison, video playback, presets, CSV/JSON reports and recoverable replacement |
| Performance | Opt-in frame recordings, ranges, percentiles, events, session comparison, measured and unavailable counters |
| Asset Intelligence | GUID, scene, build, code and runtime evidence, reachability, candidate review, paired quarantine and recovery |
| Project Diff | Working trees, folders, Git commits, verified backups, metadata snapshots, code, asset, media and 3D changes |
| Automation | Typed project rules, simulation, triggers, opt-in scheduling while Atlas runs, limits, reviews and audit history |
| Mesh Optimizer | 3D inspection, CPU rendering, constrained simplification, LODs, visual comparison, batch queue and verified exports |
| Storage | Incremental SQLite index, category breakdown, navigable folder map, utilization bars, large files and growth comparisons |
| Build Analyzer | Physical folders, Unity reports, bundle delivery, dependency paths, scene attribution, budgets and historical comparisons |
| Memory Analyzer | Format-aware estimates, multi-object simulation, device budgets and separate Editor and development player sessions |
| Smart Optimization | 33 local rules, 11 starting profiles, reviewable plans, verified recovery files, Unity requests and individual undo |
| Dependencies | Offline serialized GUID links, two-way browsing, filtering, ambiguity and optional editor evidence from [the Unity companion](docs/COMPANION.md) |
| Diagnostics | Findings with evidence and remedies, duplicate hashes, size rules, package and Git checks, explicit generated-file review and [recovery](docs/RECOVERY.md) |
| Version Control | [Git CLI](docs/GIT.md) in a trusted repository, staged and working changes, history, LFS rules, configuration proposals, commit and confirmed remote operations |
| Backups | [Full or incremental archives](docs/BACKUPS.md), integrity checks, single-file or full-project restore into new paths, interrupted-state recovery and a reader independent of the original catalog |

Keep projects and backups on trusted local storage. Close Unity and other writers before copies, restores or maintenance. Never infer that an asset is unused from the absence of a graph edge. Avoid project code and Git hooks you have not reviewed. Archives and catalogs can include private data and are unencrypted. Remote Git operations are optional and explicit.

## Build from source

Use x64 PowerShell 7.4 or newer on Windows with Git for Windows and the .NET SDK in `global.json`. In the checkout, the bootstrap script downloads the pinned SDK to `.tools` if needed, checks its SHA-512 and restores NuGet packages in locked mode. It changes no machine-wide SDK or PATH setting.

```powershell
.\scripts\Bootstrap.ps1
. .\scripts\Environment.ps1
Invoke-AtlasDotnet build Atlas.slnx -c Release --no-restore
Invoke-AtlasDotnet test tests/Atlas.Tests -c Release --no-build --no-restore
Invoke-AtlasDotnet run --project src/Atlas.Desktop -c Release --no-build
```

If the pinned SDK is already available, source `Environment.ps1` and use `Invoke-AtlasDotnet restore Atlas.slnx --locked-mode` instead of bootstrapping. Release builds treat warnings as errors. Central dependencies, per-project locks and the [runtime inventory check](scripts/Check-Runtime.ps1) support repeatable dependency resolution. Review [third-party notices](THIRD-PARTY-NOTICES.md) before changing published content.

The integration tests create synthetic Unicode projects, Git repositories and backup archives under a unique local fixture. They include a native window on a separate Windows desktop. A graphical Windows session and permission to create local test directories, a junction and a temporary file ACL are required for full coverage. The editor integration tests need a separate laboratory project. Media tests use the bundled pair. The legacy quick-export test uses the same included engine. See [laboratory setup](validation/UNITY.md) and [packaging](packaging/README.md). Run `.\scripts\Measure-Optimizer.ps1 -PerFamily 500` to measure a synthetic 1,500-file workload. `.\scripts\Test-Standalone.ps1 -Application <published-folder>` checks tool digests and exercises real software encoding, SQLite and the Git executable with a reduced Windows search path. The installation diagnostic also processes the nine historical build and memory captures, four performance recordings and the five new workflows using a disposable catalog and a separate Signal Harbor copy. For the large engineering workload run `.\scripts\Benchmark-Engineering.ps1`.

## Engineering record

- [Advanced implementation](validation/ADVANCED-WORKLOG.md), [geometry](validation/GEOMETRY-WORKLOG.md), [integration](validation/INTEGRATION-WORKLOG.md), [measurements](validation/SCALE-WORKLOG.md) and [release audit](validation/AUDIT-WORKLOG.md)
- [Engineering evidence formats, ranking and limits](docs/ENGINEERING-FORMATS.md) and [lab record](docs/ENGINEERING-LOG.md)
- [Architecture and module boundaries](ARCHITECTURE.md)
- [Roadmap](ROADMAP.md), [milestones](PROGRESS.md) and [technical decisions](docs/DECISIONS.md)
- [Acceptance matrix](docs/ACCEPTANCE.md) and [quality evidence](validation/QA.md)
- [Media pipeline and decisions](docs/OPTIMIZER-ENGINEERING.md), [FFmpeg build](tools/MediaKit/README.md), [Git build](tools/GitKit/README.md)
- [Unity companion source](packages/com.syncollapse.atlas) and [Signal Harbor](samples/Signal%20Harbor)

[Previous pre-release · 1.1.0 RC 1](https://github.com/hadqueddani/syncollapse-atlas/releases/tag/v1.1.0-rc.1) · [All releases](https://github.com/hadqueddani/syncollapse-atlas/releases)

Independent software by SYNCOLLAPSE. Unity Technologies has no affiliation with or endorsement of Atlas.
