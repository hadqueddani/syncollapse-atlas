# Architecture

## Boundary and deployment

Atlas is a single-user, offline-first desktop application. The initial target is Windows 10 22H2 and Windows 11 x64 with a private .NET 10 LTS runtime. Platform integration is isolated from indexing and domain types. The editor companion is optional and is never injected into a project. Atlas uses no accounts, mandatory telemetry, entitlement server or embedded browser. A future licensing adapter can be composed at startup without changing the file format or index.

## Modules

| Module | Ownership |
| --- | --- |
| Atlas.Core | Domain records, ports, category rules, identifiers, operation contracts and relative path validation |
| Atlas.Infrastructure | Safe local filesystem access, bounded reads, hashing, recovery primitives, platform adapters and operation logging |
| Atlas.Storage | SQLite schema, transactions, project catalog, preferences, file index, snapshots and query services |
| Atlas.Unity | Project recognition, editor resolution, project management, serialized asset readers and optional companion import |
| Atlas.Analytics | Indexing pipeline, storage reports, duplicate detection, optimization, diagnostics, graph resolution and recovery workflow |
| Atlas.VersionControl | Bounded Git process adapter, porcelain parsing, configuration inspection and explicit changes |
| Atlas.Backups | Local backup format, integrity checks, journal, snapshot creation and isolated restore |
| Atlas.Optimizer | Media discovery, recipes, Unity sidecar analysis, bounded playback, transactional encoding, recovery and its own SQLite journal |
| Atlas.Engineering | Build and bundle models, memory and session analysis, rule engine, planning, verified change journal, Unity rebuild contract and offline reports |
| Atlas.Desktop | Avalonia views, MVVM state and commands, localizable presentation, dialogs, charts, accessibility and DI composition root |
| Atlas.Tests | Unit, integration, UI and fault injection tests using disposable projects |

Core never references a user interface, database or Unity assemblies. Infrastructure depends on Core. Adapters can use Infrastructure and Core. The analytics layer coordinates storage and Unity readers. The desktop root constructs concrete services through dependency injection. Views only deal with interaction and rendering. Business commands can be exercised independently of a running window. The companion under packages/ has an Editor assembly and a recorder for Editor and development players. Unity compiles both separately from the .NET solution.

## Data flow

1. A user selects a local directory. Validate every path component, require project markers and probe bounded text headers. Do not launch an editor during discovery.
2. The catalog stores canonical roots separately from display settings. Archives are reversible catalog operations. A physical rename and a duplicate have collision checks, explicit destinations and recovery semantics.
3. A worker walks once per scan and skips reparse points. Compare length and UTC metadata with the published index, reuse parsed metadata and hashes and limit open streams. Stage changes in a transaction. Publish a new summary and the live index together. A failed or cancelled scan leaves the last committed view intact. Growth history uses summaries, not a second full copy of each tree.
4. Queries use parameters, bounded pages and indexed keys. Virtualized views consume rows on demand. Explicit selections request bounded previews and graph neighborhoods. The desktop indexer only reads asset sidecars. Offline references come from supported serialization formats. Companion evidence carries its export time and version.
5. Operations report throttled progress and accept cancellation. The UI marshals changes back to its dispatcher, invalidates stale selections and prevents overlapping mutations. Long-running filesystem work stays outside the UI thread.
6. Backups publish a manifest only after every referenced payload has been re-read and verified. Complete and single-file restores use new destinations. Temporary files and journal states distinguish recoverable interruption from success.

## Trust and recovery

Project content, imported JSON, Git filenames, sidecars and backup manifests are untrusted. Reject absolute, traversal, stream, reserved and mixed-separator escape paths. Validate parents and refuse symbolic links and junctions. Never follow project data into another tree on purpose. A check followed by a filesystem operation is not a sandbox against an adversary replacing directories concurrently. Use trusted local roots and OS access controls.

Git uses a resolved executable, argument lists, no shell, bounded output and explicit actions for network access. Do not store credentials or automatically stage unrelated files. Git repositories and Unity code may execute project-defined code in their own tools. Trust is required before opening projects or authorizing Git writes. Keep logs free of file contents, command output and credentials.

Only named generated files can enter a cleanup plan. Re-check each file after review, keep recovery data, never remove project directories automatically, and never modify GUIDs. A finding is evidence with a confidence level, not permission to modify an asset. All restore and conversion outputs default to new files. Backup manifests protect against accidental corruption and are not proof of authenticity against coordinated malicious edits.

## AssetOptimizer

The desktop composes a separate media workspace with the same project selector, themes, cancellation scope and dispatcher as the project tools. The shell coordinates views. MediaCatalog streams supported paths through bounded workers, reads Unity importer evidence and caches results by path, size, timestamp and sidecar signature. The source is hashed again under a read lock before processing. Unity paths are classified independently of the active project.

MediaStore opens `optimizer.sqlite3` lazily. Keeping the journal separate prevents project indexing from holding a write lock on the media queue. The planner allocates unique outputs and checks free space across destinations and the recovery volume. An immutable, single-use plan captures all settings and reviewed paths. A replacement additionally requires the ID of this approved plan. MediaQueue schedules work according to priority, worker limit and estimated working memory. Pause gates dispatch. Active processes use argument lists, cancellation, timeout and bounded output.

NativeImages uses SkiaSharp. ToolPair resolves FFmpeg and FFprobe beside Atlas, or a trusted explicit override. EngineDiscovery enumerates capabilities and tests encoders. Atlas uses the CLI boundary for the shared FFmpeg build and the independent Git CLI. No multimedia process needs network access. Optional GPU drivers are detected at runtime. Source archives, build recipes and notices accompany both standalone tools.

A conversion stages data next to its destination in a newly reserved file. Recovery checks the recorded file identity and owning paths. Encoded output is inspected, decoded, checked against the requested geometry, streams and timing, and hashed before publication. Same-rate lossless PCM can be checked sample by sample. A same-format replacement adds a durable verified backup before the final atomic operation. Startup reports unfinished publication without assuming completion or replaying a write. See [engineering notes](docs/OPTIMIZER-ENGINEERING.md).

## Engineering workspace

- `EngineeringWorkspace` composes the existing project, scanner and media services with `Atlas.Engineering` through desktop dependency injection. The three MVVM pages share project-specific selections. Views have no direct filesystem mutations. The inspector and commands use the existing application shell. Paged evidence lists use Avalonia virtualization. Background work uses cancellation tokens, generation checks and bounded media readers.
- `Data` owns a separate WAL database with a version gate, migration, per-project capture and sequence keys, idempotent content digests, cached resource descriptions and a recoverable operation journal. Changes to the original catalog add read paths and indexes. No prior catalog needs to be discarded. Local engineering settings and recovery files travel with the corresponding data directory.
- `Build` handles structural registration, streamed capture validation, grouped contributions, scene and bundle indexes, stable identity comparisons, optional budgets and explicit Windows rebuilds. `Memory` combines importer snapshots, file headers and existing AssetOptimizer metadata. Temporary simulations are immutable projections. Measured sessions retain their recorder origin.
- `Smart` reads existing graph, diagnostics, verified duplicate, Git trust and backup information. Rules emit immutable findings. Re-evaluation uses source and sidecar evidence, active captures, settings and project revision. A verified recovery copy precedes execution. Eligible local generated files use one boundary. Import changes require separate confirmation inside the optional Unity companion. The file protocol uses no socket. Reconciliation is independent of UI lifetime.
- `Reports` emits typed tables to JSON, CSV and offline HTML. Masked output is the default for analysis reports. A portable capture contains original identifiers. See [formats and calculations](docs/ENGINEERING-FORMATS.md) and [failure handling](docs/RECOVERY.md).

## Evolution

SQLite changes are versioned. Data export and backup schemas have explicit format versions. New classification or dependency readers must invalidate the relevant metadata cache. Changes affecting filesystem scope, release dependencies or recovery behavior require tests and a decision note. See [technical decisions](docs/DECISIONS.md).
