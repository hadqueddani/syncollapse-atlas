# Release notes

## 1.3.0 Preview 1 · 21 December 2026

- Record frame timings from Unity Play Mode and development players. Navigate ranges, slow frames and events, compare sessions and follow related scene assets. Unavailable counters remain visibly unavailable.
- Trace assets through serialized GUIDs, the editor, code, historical builds and observed loads. Inspect uncertain matches and protected assets. Quarantine requires reviewed paths and recoverable asset and metadata pairs.
- Compare projects, working files, local Git revisions, backups and saved snapshots. Inspect code, supported Unity properties, media and geometry. A metadata snapshot alone cannot restore a project.
- Simulate and schedule local automation with project-specific permissions and step history. Imported rules start disabled. Keep Atlas running for scheduled work.
- Added 3D inspection, software rendering, reduction, protected regions, LOD chains, visual comparison and batch export to AssetOptimizer. Exported levels are checked by reopening them. Unsupported rigs and animation stay protected.
- Expanded Signal Harbor with Marker Run, recordings, example rules and a reference revision. Added frame and geometry recommendations to Smart Optimization and opened evidence search across workspaces.
- Added the optional Unity package as a local tarball. Includes opt-in capture and import reporting, editor coordination and a static LODGroup importer.
- Added comparison storage settings, improved large-index writes and fixed a retained analysis when leaving the inspector. Updated the English and Spanish guides, recovery and privacy information.
- The [Windows preview and optional Unity Companion](https://github.com/hadqueddani/syncollapse-atlas/releases/tag/v1.3.0-preview.1) are available on GitHub. The Windows packages are unsigned. Keep a private copy of the complete closed workspace before upgrading. Validate exported assets in your target engine before replacing anything.

## 1.2.0 RC 1 · 21 December 2026

- Added Build Analyzer with local build history, comparison against one baseline, budget warnings, output and packed distributions, scene links and bundle groups. Register an existing folder for a structural analysis.
- Added Memory Analyzer with texture, geometry, audio and render surface models, six platform families, editable budgets, multi-selection simulation, measured timelines and snapshot comparisons. Editor and development-player observations remain separate from projections.
- Added Smart Optimization with 31 deterministic rules, 11 editable starting profiles, configurable ranking, exclusions, conflict checks and reviewable recovery. Synthetic inputs are excluded by default. A plan that uses them is read-only.
- Extended the optional companion with user-enabled build reports, inventory export, development recordings and a reviewed importer workflow. Apply and undo require a trusted project and separate consent inside Unity. A clean build cache is an explicit option.
- Added local HTML, CSV and JSON reports with masked export, bilingual help and a second original Signal Harbor scene with nine real captures. Use Ctrl+Shift+1, Ctrl+Shift+2 and Ctrl+Shift+3 for the new workspaces.
- Reused indexed hashes and media metadata. Added an independent SQLite evidence store and migration tests. Existing project and media catalogs stay in place.
- Windows x64 evaluation build, unsigned. Validation used Windows 11 and Unity 6000.3.8f1. Windows 10, other Editor versions, physical mobile devices and a live Addressables package require further qualification.

## 1.1.0 RC 1 · 20 December 2026

- Added AssetOptimizer to Atlas with a shared project selector, drag and drop, recommendations, searchable queue, editable presets, comparison and history. Switch with Ctrl+Shift+O.
- Added local image, audio and video conversion using SkiaSharp and the included FFmpeg 8.1.4 and FFprobe tools. Tested CPU encoders remain available when GPU acceleration is absent.
- Added bounded parallel batches, pause at file boundaries, cancellation, retry, a progress and resource monitor, verified output metrics, and CSV and JSON reports.
- Added output review, protection for Unity importer data, optional replacement with a separate recovery copy and interruption handling. Originals are preserved by default.
- Included a compact Git fallback with local and HTTPS transports. Added one-commit identity prompts and an LFS staging guard.
- Added tool source archives, build instructions, expanded notices, bilingual offline help and a local installation self-test. Review codec rights before public distribution.

## 1.0.0 RC 1 · 20 December 2026

First Windows x64 release candidate of SYNCOLLAPSE Atlas. Includes a self-contained per-user MSI, a portable ZIP, local manuals, the Signal Harbor sample and optional editor companion 1.0.0.

- Added a searchable Unity catalog, exact editor selection, protected copies and renames, tags, favorites and reversible archiving.
- Added incremental storage indexing, virtualized file browsing, bounded media and text previews, GUID inspection, size maps, category breakdowns and history comparisons.
- Added evidence-based diagnostics, SHA-256 duplicate detection, generated-file review and recovery. Optional conversion writes a new copy.
- Added a navigable dependency graph with offline and editor evidence and an editor-only, one-way local snapshot exporter.
- Added Git CLI inspection, review of staged changes, explicit local commits, controlled remote operations and Unity configuration proposals.
- Added verified full and incremental backups, an independent backup reader, isolated file and project restoration and interruption handling.
- Added English and Spanish interfaces, light and dark themes, keyboard navigation, the command palette and persistent preferences.

## Scope of this candidate

This build is unsigned. Testing used Windows 11 x64 and Unity 6000.3.8f1. Further platform coverage includes Windows 10, other editor versions, physical audio output and additional display hardware. Remote Git tests used a disposable local origin. Production Git servers and credentials depend on their own configurations.

The index is a point-in-time observation. Rebuild after size-preserving edits with unchanged timestamps. Dynamic loads may have no discoverable edge. Backups are unencrypted and incremental packs need the packs they reference. Media support is bounded. Some stream inputs require a different external converter. Read the guide before performing any operation that changes files.
