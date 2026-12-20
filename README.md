# SYNCOLLAPSE Atlas

**1.0.0 RC 1 · Windows x64**

A local workspace for Unity projects, assets, storage analysis, dependency inspection, version control and verified recovery. English and Spanish, light and dark themes. The application works without Unity running and has no sign-in, telemetry client, subscription or remote activation.

[Install](docs/INSTALL.md) · [English manual](docs/index.html) · [Guía en español](docs/es.html) · [Privacy](docs/PRIVACY.md) · [Release notes](CHANGELOG.md) · [Verification](validation/QA.md)

![Atlas first launch with the original Signal Harbor project](validation/first-use.png)

## Run the application

A verified local build appears in `Distribution/1.0.0-rc.1/`. Either open the MSI at its default per-user location, extract the complete portable ZIP or start `Portable/SYNCOLLAPSE Atlas/Atlas.Desktop.exe` in place. Keep the libraries and content directories with the executable. The runtime is bundled. Checksums are in `SHA256SUMS.txt`. These builds are **unsigned**.

Choose **Create demo copy** for an independent working copy of Signal Harbor. Inspect **North Light.prefab**, follow its audio and material dependencies and compare the two identical images in **Diagnostics → Duplicates**. Try a backup to a separate folder and restore it under a new name. The sample requires no account, Git service or Unity installation for these operations.

Use **Add project** for an existing local folder, or **Find projects** to inspect a parent directory. Select **Scan** to populate file views. The active project selector, global search, inspector and status line follow the current context. **Ctrl+K** opens commands. **F1** opens the offline manual. To change languages choose **Settings → Language → Español → Save**.

## Capabilities and safety

| Area | Behavior |
| --- | --- |
| Projects and Assets | Bounded discovery, exact editor matching, favorites, tags, reversible archive, reviewed rename, verified duplicate, tree and paged list/grid, media and text previews, paths, metadata and GUIDs |
| Storage | Incremental SQLite index, category breakdown, navigable folder map, utilization bars, large files and growth comparisons |
| Dependencies | Offline serialized GUID links, two-way browsing, filtering, ambiguity and optional editor evidence from [the Unity companion](docs/COMPANION.md) |
| Diagnostics | Findings with evidence and remedies, duplicate hashes, size rules, package and Git checks, explicit generated-file review and [recovery](docs/RECOVERY.md) |
| Version Control | [Git CLI](docs/GIT.md) in a trusted repository, staged and working changes, history, LFS rules, configuration proposals, commit and confirmed remote operations |
| Backups | [Full or incremental archives](docs/BACKUPS.md), integrity checks, single-file or full-project restore into new paths, interrupted-state recovery and a reader independent of the original catalog |

Keep projects and backups on trusted local storage. Close Unity and other writers before copies, restores or maintenance. Never infer that an asset is unused from the absence of a graph edge. Avoid project code and Git hooks you have not reviewed. Archives and catalogs can include private data and are unencrypted. Remote Git operations are optional and explicit.

## Build from source

Use x64 PowerShell 7 on Windows with Git for Windows and the .NET SDK in `global.json`. In the checkout, the bootstrap script downloads the pinned SDK to `.tools` if needed, checks its SHA-512 and restores NuGet packages in locked mode. It changes no machine-wide SDK or PATH setting.

```powershell
.\scripts\Bootstrap.ps1
. .\scripts\Environment.ps1
Invoke-AtlasDotnet build Atlas.slnx -c Release --no-restore
Invoke-AtlasDotnet test tests/Atlas.Tests -c Release --no-build --no-restore
Invoke-AtlasDotnet run --project src/Atlas.Desktop -c Release --no-build
```

If the pinned SDK is already available, source `Environment.ps1` and use `Invoke-AtlasDotnet restore Atlas.slnx --locked-mode` instead of bootstrapping. Release builds treat warnings as errors. Central dependencies, per-project locks and the [runtime inventory check](scripts/Check-Runtime.ps1) support repeatable dependency resolution. Review [third-party notices](THIRD-PARTY-NOTICES.md) before changing published content.

The integration tests create synthetic Unicode projects, Git repositories and backup archives under a unique local fixture. They include a native window on a separate Windows desktop. A graphical Windows session and permission to create local test directories, a junction and a temporary file ACL are required for full coverage. Two editor integration tests and a real conversion test report as skipped without their optional inputs. See [laboratory setup](validation/UNITY.md) and [packaging](packaging/README.md). Editor and media tooling are external to the desktop product.

## Engineering record

- [Architecture and module boundaries](ARCHITECTURE.md)
- [Roadmap](ROADMAP.md), [milestones](PROGRESS.md) and [technical decisions](docs/DECISIONS.md)
- [Acceptance matrix](docs/ACCEPTANCE.md) and [quality evidence](validation/QA.md)
- [Unity companion source](packages/com.syncollapse.atlas) and [Signal Harbor](samples/Signal%20Harbor)

Independent software by SYNCOLLAPSE. Unity Technologies has no affiliation with or endorsement of Atlas.
