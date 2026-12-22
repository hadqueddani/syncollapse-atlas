# SYNCOLLAPSE Atlas

The deliverable is a standalone, local Windows x64 workstation for Unity developers. Release work is tracked in [PROGRESS.md](PROGRESS.md). A phase is complete when its implementation, relevant automated tests and evidence exist. Failed checks and pending hardware or platform checks remain explicit.

**20 December 2026** · The initial six phases shipped locally as 1.0.0 RC 1. The 1.1.0 RC 1 milestone adds the integrated AssetOptimizer and self-contained tool distributions. [QA results and remaining release checks](validation/QA.md) cover the acceptance matrix. [Build and distribution evidence](validation/distribution-1.1.json) identifies the exact source revision behind the installer and portable edition. Public release is separate and requires publisher review.

**21 December 2026** · 1.2.0 RC 1 adds the three connected engineering workspaces for local evaluation. [Trace](docs/ENGINEERING-LOG.md) and [technical evidence](docs/ENGINEERING-QA.md). Public distribution is a separate publisher action.

## 1 · Foundations

- Create an isolated repository and pin a supported SDK, dependency versions and a repeatable build.
- Define filesystem boundaries, SQLite persistence, safe project detection, metadata, launch, discovery, favorites, tags, archive, rename and duplicate.
- Establish the Avalonia shell, brand, dual themes, English and Spanish, commands and project workflows.

## 2 · Analysis

- Stage and publish cancellable scans, preserve prior results, reuse unchanged metadata, query bounded result sets.
- Deliver the tree, list and grid, previews, file actions, contextual inspector and global search.
- Display navigable category, directory, treemap, file and growth views with snapshot comparison.

## 3 · Tools

- Hash same-size candidates and find measurable issues with explicit evidence and recovery estimates.
- Introduce conservative diagnostics and explicit review, confirmation, quarantine and recovery. Keep originals and metadata untouched.

## 4 · Integrations

- Resolve GUIDs, distinguish ambiguous, unresolved and observed references. Build navigable dependency graphs with provenance.
- Offer an optional Unity Editor UPM exporter with read-only snapshots and a versioned local exchange. Importer requests in 1.2 require separate approval.
- Implement Git CLI inspection and explicit commit, fetch, fast-forward pull and push. Test against isolated local repositories.

## 5 · Protection

- Provide full and incremental backups, cache exclusions, integrity verification, browsing and separate restores.
- Cover partial operations, cancellations, tampering, locks and recovery. Keep failed operations discoverable.

## 6 · Distribution

- Ship a self-contained Windows x64 build, installer, portable package, notices, guides, privacy policy, release notes and an original demonstration project.
- Run release builds, automated tests, UI exercises, large-tree benchmarks, offline launch and install/restore checks. Document limitations and remaining release gates.

## Acceptance

[Acceptance test matrix](docs/ACCEPTANCE.md) is the release checklist. Each milestone is tested on isolated fixtures before integration. An unavailable feature must be disabled or identified explicitly. No fabricated projects, charts or health signals are permitted.

## 7 · AssetOptimizer and independent deployment

- Integrate a second media workspace with one shared project catalog, separate SQLite queue, startup recovery and bilingual documentation.
- Add image, audio, video, project analysis, typed presets, controlled parallelism, verification, A/B comparison, measurable results and report export.
- Ship built-in software codecs, optional GPU detection and a Git CLI fallback. Carry notices, matching source inputs and build recipes with all Windows packages.
- Validate installed and portable behavior under a reduced Windows environment. Keep testing on additional OS, driver, audio device and hardware combinations on the release checklist.

## 8 · Project engineering

- Integrate build reports, structural folder analysis, scene and bundle attribution, local history, limits and multi-build comparison.
- Separate memory models, device settings, historical counter sessions, texture and audio simulation and conditional object inventory.
- Keep deterministic recommendations independent of apply authority. Check exact affected files, evidence, available space, Git, verified recovery and explicit confirmation. Keep separate local and Unity authorization paths.
- Exercise the complete workflow on copied Signal Harbor and isolated Windows test data. Record the [acceptance evidence](docs/ENGINEERING-QA.md) and [limits](docs/ENGINEERING-FORMATS.md).

## 9 · Advanced engineering tools · 1.3.0 Preview 1

- Integrate opt-in frame recording, range inspection, usage evidence, version comparison, local automation and static mesh optimization with the existing workspaces.
- Exercise the tools on the expanded Signal Harbor and compare against the preserved 1.2 reference. Keep partial evidence, weak inferences and unsupported model channels visible.
- Measure the native desktop, synthetic trees and timelines, recorder overhead and dense meshes. Verify recovery, package integrity and the offline manuals. See the [audit ledger](validation/AUDIT-WORKLOG.md) and [measurements](validation/SCALE-WORKLOG.md).
- Distribute the verified Windows packages, Unity Companion and SHA-256 checksums as an [unsigned GitHub pre-release](https://github.com/hadqueddani/syncollapse-atlas/releases/tag/v1.3.0-preview.1). Preserve prior builds and catalogs.

Before general availability, qualify Windows 10 and additional Unity versions, real Addressables package layouts and targets outside the tested Windows platform. Complete publisher signing, review licensing and test the signed installer again. Keep source projects and public releases under user control.
