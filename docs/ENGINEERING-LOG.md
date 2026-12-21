# Advanced project optimization • 1.2.0 RC 1

Local work started on 21 December 2026 from `1a05550` on `feature/advanced-project-optimization`. The earlier 1.1.0 RC 1 packages and public repository are outside this release operation.

## Design decisions and acceptance

- Extend the .NET 10 solution with `Atlas.Engineering`. Keep business rules independent of Avalonia. Reuse the current project scan, GUID graph, media metadata, operation catalog, Git trust boundary, progress, cancellation, language and UI resources. Keep long calculations off the dispatcher.
- Keep immutable build, importer and measurement evidence in a separate versioned SQLite store in the active local data directory. Reject unsupported schema versions. Commit imports only after structural and semantic validation. Existing project and media databases must remain usable.
- A compiled directory provides file evidence only. Keep output, installed, download, source, imported, packed, measured native, estimated CPU and GPU quantities distinct. Keep remote bundle content out of local totals. Label the scope and confidence of every estimate.
- The companion is opt-in. It exchanges local versioned data files. Applying an importer plan must require review in Unity, source and metadata guards, a verified backup, a journal and post-import checks. Offline operations are restricted to eligible generated files. Never remove a source asset based on reference counts.
- Accept after a real project copy supports build import, exploration, comparisons, graph navigation, memory estimates, session inspection, simulation, contextual advice, safe plan execution and reversal, report export, light/dark English/Spanish screens and a clean distribution test. Only synthetic workspaces or Signal Harbor copies may receive writes during validation.

## Work record

- Inspected all repository areas, dependency pins, storage schema, shell, themes, companion, Signal Harbor, QA and packaging paths. The existing acceptance run passed 134 tests at the base revision. SDK 10.0.405 and Unity 6000.3.8f1 are available. Selected an additive assembly with existing dependencies. The package continues to target Unity 2022.3 or newer. Actual editor checks depend on installed versions.

- Added the versioned engineering store, bounded streaming JSON, build folder inspection, packed attribution, scene breadth-first traversal, bundle relationships, comparison and optional budgets. Six dedicated xUnit tests passed in Release, including rollback of malformed imports, cycles, path validation, remote bundles and the v1 to v2 migration. The local shell now targets 1.2.0 RC 1.
- Implemented aligned texture/mip calculations, mesh streams and attribute accounting, audio representations, render targets, device budgets, virtual changes, editor inventory, measurement sessions and offline metadata reuse. Added a single ordered project-index query with incoming-reference probes. The 49 engineering tests passed. A changed sidecar invalidated cached estimates, two subassets shared one file contribution and intermittent growth did not trigger the sustained-growth indicator.
- The deterministic rule engine, 11 profiles, independent priority weights, profile JSON and multi-action planner passed targeted checks. Quarantine is limited to individually reviewed generated files. Every original is copied and verified before confirmation. The 59 engineering tests passed, including a changed file with identical timestamp and size, locked source, damaged backup, cancellation after the first move, restart recovery of a staged file, single-file restoration and refusal to overwrite a newer file.
