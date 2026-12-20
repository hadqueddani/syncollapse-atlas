# Release notes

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
