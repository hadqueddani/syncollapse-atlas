# Engineering decisions

## 2026-12-20 · Runtime and repository

A dedicated Git repository at SYNCOLLAPSE Atlas isolates this product from sibling Unity projects. The system SDK is 9.0.203. A verified, repository-local Windows SDK 10.0.405 avoids global changes. Use the [supported .NET 10 LTS release](https://dotnet.microsoft.com/en-us/platform/support/policy) and [Avalonia open-source components](https://avaloniaui.net/platforms) only. Target the [Windows x64 matrix](https://docs.avaloniaui.net/docs/supported-platforms). Avoid commercial-only controls. Pin and audit NuGet packages and collect their notices from the actual release dependency graph.

## 2026-12-20 · Data and safety

Use SQLite in WAL mode for atomic snapshots and concurrent read access. Keep the current file inventory and historical summary data. A file must be hashed for a content equality claim. A name match or graph visibility cannot prove that an asset is unused. Prefer reversible catalog archiving and a recoverable file quarantine. Use a versioned file exchange for editor integration with no socket, code execution or background polling. Choose SHA-256 streaming verification and manifests for backups. Test against isolated fixtures.

## 2026-12-20 · Index and previews

Keep Windows' direct Win32 backend and the same SkiaSharp version as Avalonia. NAudio.WinMM 2.4.0 supplies local WaveOut and ACM decoding without a web player. Use a two-decoder semaphore, dimensions and size limits, explicit audio playback and bounded text. SQLite uses prepared commands, a temporary seen-key table, a single writer, a maximum of four parsing workers and a batch of 384. Skip unchanged length and UTC modification pairs. A manual rebuild bypasses the cache. Re-attempt locked sidecars even with unchanged timestamps. Categorize binary or unsupported serialized formats without claiming full reference coverage. Query live rows in pages and retain historical totals.

## 2026-12-20 · Dependency evidence

Prefer an explicit, versioned [local export](COMPANION.md) over an always-open editor bridge. Preserve the offline graph and allow comparisons. Store editor observations separately and label changed evidence. Neither graph is a reachability proof. The original Signal Harbor demonstration and its importer were created and tested entirely in isolated workspaces.

## 2026-12-20 · Git

Use explicit session trust, structured arguments, no shell, literal pathspecs, a null-terminated status protocol and bounded asynchronous streams. Retain the local client's configured author and authentication. Never persist credentials, raw stderr or the reviewed endpoint. Restrict Git writes to ordinary worktrees rooted at the project. Recheck the index at commit time. One origin, explicit refs and fast-forward pulls keep the effect understandable. Details in [GIT.md](GIT.md).

## 2026-12-20 · Backup storage

Choose one immutable local pack per snapshot and a complete manifest with direct references to unmodified byte ranges. This avoids creating a separate filesystem object per tiny asset. Each full pack stands alone. Incremental validation rereads inherited bytes. New files and restored directories are staged and published under a previously vacant name. [Backups](BACKUPS.md) documents integrity, interrupted recovery, storage tradeoffs and platform limits.

## 2026-12-20 · Distribution

A Windows per-user MSI uses the [Windows Installer installation context](https://learn.microsoft.com/en-us/windows/win32/msi/installation-context), built-in Windows actions and embedded MSZIP media. There are no downloaded setup engines, online installers or custom executable actions. Use a separate self-contained ZIP with a portable.flag file for removable use. Public distribution still requires publisher review and signing. The Windows backend uses [explicit text shaping](https://docs.avaloniaui.net/docs/avalonia12-breaking-changes) and a native install launch gate, since headless tests alone cannot establish backend readiness.


## 2026-12-20 · Quality gates

Defer preference writes while a single long operation owns SQLite. Read-only queries can keep using their prior WAL snapshot. Cap pending serialized input at 12 MiB per scan batch, with a larger individual file streamed alone. Only the largest 24 roots are drawn in the folder map and the heading reports truncation. File and category totals use the complete latest index. Do not infer physical disk space from sparse lengths or the responsiveness of native Windows rendering from headless dispatcher intervals. Measure those behaviors separately.

## 2026-12-20 · Installer verification and offline help

Use a small English Windows Installer wizard with no external executable custom actions. Its repair uses the [standard omus mode](https://learn.microsoft.com/en-us/windows/win32/msi/reinstallmode). Recaching the active installer caused an avoidable deferred restart in a lab test. The release check treats [restart-required responses](https://learn.microsoft.com/en-us/windows/win32/msi/error-codes) as release blockers. Use the default per-user profile drive. For alternate volumes the portable edition avoids Windows Installer rollback files.

The development-only integration test gives its own msiexec client a dedicated [Windows desktop](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-createdesktopw) via [STARTUPINFO](https://learn.microsoft.com/en-us/windows/win32/api/processthreadsapi/ns-processthreadsapi-startupinfow). Only expected controls of this process receive [button clicks](https://learn.microsoft.com/en-us/windows/win32/controls/bm-click). The test never switches input desktops. It refuses existing related installations and shortcuts. Require complete deployed hashes, the actual shortcut target and final absence of registered binaries. Log cleanup code 2911 separately only when the message names the system rollback directory and that directory no longer exists. The test never changes Windows Installer permissions or cleans its internal folders.

Generate offline HTML with PowerShell from the same Markdown that ships. Keep a local-only style sheet, no scripts or remote embeds, stable section links, an English and Spanish language switch and separate full license texts.

## 2026-12-20 · Protect files during staging and integration

Reuse the source-tree membership and file metadata check between backup and duplication. Directory timestamps can change as NTFS closes handles. Compare directory names, file names, sizes and UTC timestamps. A stable snapshot still requires other writers to be closed.

For a confirmed pull, request only the selected branch from [origin](https://git-scm.com/docs/git-fetch), check the fetched commit against the remote-tracking ref, re-read the approved local state and integrate that exact commit using [fast-forward and ignored-file protection](https://git-scm.com/docs/git-merge). This client exposes ignored-file protection on merge. A failed integration can still update the remote-tracking ref. Single-file staging refuses directories.

## 2026-12-20 · Discovery, display size and validation

A marker named `.atlasignore` omits a tree from discovery without parsing any instructions from it. Both Atlas source workspaces and deployed copies include this marker. The application never adds it to the user's Unity projects. Exclude only the exact GUID-shaped partial folder names created by this product. Manual registration still validates the selected project.

Treat narrow layouts as transient presentation decisions. Preserve manual sidebar choices and store the requested inspector width independently of the width available on a smaller display. The [Avalonia GridSplitter](https://github.com/AvaloniaUI/Avalonia/blob/544998eebf83ef4682b3201b40118a5554f9a69d/src/Avalonia.Controls/GridSplitter.cs) supports keyboard and mouse operation. Only compact pages with stacked panes get an extra scroll range. Keep dialog choices on screen by bounding the explanation and review list separately.

Use a separate native process for the Win32 test, with its dedicated desktop assigned before COM initialization. [Assigning a desktop after a thread owns a window](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setthreaddesktop) can fail. Measure live message handling and headless layout/dispatcher behavior separately. Load the actual release executable and check native module paths for the installer and portable launch tests.

## 20 December 2026 · AssetOptimizer

Use a separate optimizer module behind the existing Avalonia shell. Keep recipes, process execution, media metadata, output plans and publication independent of the UI. Select SkiaSharp for stills and a source-built FFmpeg pair for the broader codec matrix, software fallback and streaming verification. A developer workstation’s installed codec set cannot define the shipping feature set.

Keep external tools as independent processes. Ship corresponding source and complete notices with every archive. Select a full configured Git first when possible, with a compact fallback for ordinary repositories. The package review distinguishes copyright licenses from patent permissions. Commercial distribution requires a market-specific decision on applicable codec rights.

Record a job in a separate WAL journal. Use an immutable plan, a second approval for replacement and a full verified recovery copy. Store identifiers for owned temporary files. Check content and importer hashes again after encoding. A crash during publication requires review. Historical reduction is signed input size minus verified output size. A separate exported copy can increase total disk usage.

See [the optimizer engineering record](OPTIMIZER-ENGINEERING.md) for codec, performance and validation decisions.

## 21 December 2026 · Build, memory and optimization

- Add Atlas.Engineering behind the existing desktop composition root. Reuse the catalog, scanner, guard functions, discovery, media records, diagnostics, Git reviews and backup history. A separate SQLite file allows an additive migration, streaming transactions and local history without invalidating existing projects.
- Store original, imported, packed, file, installed and download sizes as separate nullable dimensions. Keep estimated CPU and GPU data independent of actual counters. Preserve scope, platform, origin and limitations. No universal quality or device budget.
- Use typed local JSON contracts. Avoid network listeners, automatic package changes or mandatory Memory Profiler or Addressables dependencies. An unknown or partially supported layout remains partial. Preserve the Editor-versus-Player distinction and mark synthetic evidence.
- Plan before writing. Use content digests, stable GUIDs, companion evidence, current repository trust, independent user approval and a journal. A current backup is required for the selected files even if an earlier backup exists. Split Editor requests from reversible local cleanup. Recovery files must be retained for undo.
- Prefer source-level evidence over estimates of player size. An incremental Unity build requested with detail may return no packed records. Expose a separate clean-cache option with an explicit warning and preserve project build settings. The [format and algorithm reference](ENGINEERING-FORMATS.md) documents priorities, confidence and comparison limits.

## 21 December 2026 · Advanced engineering

- Use a bounded append-only stream from the companion, a final footer and a local rename. Read only complete rows and import the finished artifact through the normal validator. Avoid network listeners and privileged services. Tests include paused frames and publication during a disconnect.
- Use Roslyn syntax and bounded local evaluation without loading the game's assemblies. Carry confidence and identity through the graph. Never equate an absent link with permission to edit. Share the Smart Optimization journal and verified pair recovery for quarantines.
- Use raw local Git object reads, validated archives and immutable snapshot facts. A comparison must leave the working tree, index, backup and history untouched. Read detail bytes only for sources that can supply them and validate their identity.
- Model rules with a finite set of typed predicates and effects. Imported documents start disabled. Share planning between dry run and execution. Keep unsupported observations unknown, restrict writes to reviewed destinations and retain audit outcomes after interruption.
- Prefer a small separately built worker for narrowly scoped FBX, OBJ and mesh operations. Keep format-specific validation, a CPU renderer, verification and error analysis in managed code. This preserves operation on machines without optional GPU or converter packages. See [geometry alternatives and verification](../validation/GEOMETRY-WORKLOG.md).
- Distribute the UPM folder in both application editions and a separate version-matched local tarball. Publisher signing and any submission to a store remain separate decisions.
