# Optional Unity companion

Atlas scans and reads supported serialized files while Unity is closed. A snapshot adds direct links from the Unity Editor and importer details. The asset snapshot is a local transfer initiated by the user. Build, memory and importer review have separate data contracts.

Choose either local source. Save `SYNCOLLAPSE-Atlas-Companion-1.3.0-preview.1.tgz` in a stable folder, use Package Manager's [Install package from tarball](https://docs.unity3d.com/6000.3/Documentation/Manual/upm-ui-tarball.html) and continue with step 3. If you use the folder shipped inside Atlas, follow all five steps. Keep the original source available to Unity.

1. Copy **Extras/com.syncollapse.atlas** to a stable, user-owned directory. Keeping the package outside the installation avoids losing the local link on uninstall.
2. In a trusted project use Unity Package Manager's [Install package from disk](https://docs.unity3d.com/6000.3/Documentation/Manual/upm-ui-local.html) and select that copy of package.json. Most tools run inside the editor. The optional recording component is compiled for the editor and development players. This step changes the project's package configuration in Unity. Atlas never edits it.
3. After importing finishes, choose **Tools → SYNCOLLAPSE Atlas → Export asset snapshot**. Use Unity's Progress window to cancel. Export reads AssetDatabase, build-scene status, the active render pipeline, package names and versions, asset types and selected importer/prefab properties. It does not open scenes or save assets.
4. Run a scan in Atlas, open **Dependencies → Import snapshot** and inspect the date. Toggle **Use editor data** for comparison with the offline graph. Re-export after migrating the project, changing Unity versions or editing assets.
5. For batch validation the editor entry point is **Syncollapse.Atlas.AtlasExport.ExportBatch**. Use only in a separate closed project, with the exact editor version.

## Engineering companion commands

The build, memory and optimization chapter covers the workflow. The optional package declares Unity 2022.3 as its minimum. The actual validation target for this preview is 6000.3.8f1 on Windows x64. A compatible Addressables extension can export layouts when already installed. No package is fetched to implement the basic features.

- **Build** exports the latest report, offers opt-in post-build recording and can explicitly build an already selected Windows target. The full rebuild choice clears cached build results after confirmation.
- **Memory** reads inventory, records Play Mode and saves optional object inventories. The player entry point requires a development build with an explicit duration. Release builds do not contain the recorder logic.
- **Optimization** reads a reviewed local change or undo request with explicit approval. Changes to compatible importers can rewrite sidecars. Preserve both the desktop backup and Unity's transaction directory. The review window offers a Spanish setting.

- **Performance → Record frames** supports immediate and scheduled Play Mode recording. The optional development-player arguments, events, supported counters and file protocol are in the Engineering tools chapter and `ADVANCED-FORMATS.md`. Preserve finished recordings separately from generated Unity folders.
- **Automation → Report asset imports** opts into a bounded local history. Rules live in Atlas. Importing a model in Unity cannot authorize a change to an original file.
- **Optimization → Coordinate asset quarantine** holds editor refresh during the reviewed move. Close Unity instead if a valid lease cannot be established. The LOD importer can read an explicitly copied `.atlaslod` file and produce a static LODGroup. Keep the package installed while using those files.
- `ATLAS_DISABLE_PERFORMANCE` removes the frame recorder. `ATLAS_DISABLE_COMPANION` excludes both assemblies. If a script calls the opt-in API, guard it with the same defines and editor or development build condition. See the package README for an example.

The desktop reads the individual JSON reports you select. Use the installed `ENGINEERING-FORMATS.md` for versioning, limitations, API references, scoring and the request protocol. A manual project rebuild runs trusted project code. Unity may contact its own services. Work only in projects you trust.

## Exchange v1

The editor writes UTF-8 newline-delimited JSON to a unique temporary file and publishes it at **Library/SyncollapseAtlas/export-v1.ndjson** on completion. A canceled export preserves the previous published file. A whole Library rebuild discards the file. The last successful import remains in Atlas's local database. There is no listening port, background service, startup watcher, executable payload, account or access token.

| Record | Required content |
| --- | --- |
| header | kind, version 1, absolute root, UTC .NET ticks, editor, pipeline, importing flag, packages and diagnostics arrays |
| asset | kind, canonical slash-separated path in Assets, 32 hex GUID, type, importer, detail and direct dependency path array in Assets or Packages |
| complete | kind, count of asset records and failed inspection count |

The desktop reader checks paths, project identity, editor version, GUID syntax, ordering and counts before committing a single SQLite transaction. It rejects links and traversal. Limits include 512 MiB per snapshot, 4,194,304 characters per line, 1.5 million assets and 12 million links. Imported text is data. It cannot dispatch commands. The same user can edit these files, so only import exports from trusted workspaces. These checks do not authenticate the author.

## Interpreting results

- **AssetDatabase** indicates what the editor reported at export time via [GetDependencies with recursive disabled](https://docs.unity3d.com/6000.3/Documentation/ScriptReference/AssetDatabase.GetDependencies.html). Snapshot information can age. The reader lowers certainty for changed sources or targets, conflicting GUIDs, or assets missing from the index.
- **YAML** is evidence inferred from serialized GUIDs resolved through .meta files. Duplicated owners and unresolved references need manual inspection. A package, native object, ignored directory, binary file, or an interrupted import can explain a gap.
- Runtime code, Addressables, Resources and custom loading can hide relationships. A missing edge cannot justify deleting an asset. Importer information is a snapshot and individual failures appear in the inspector.
- Initial path enumeration and individual Unity API calls run on the editor thread. The interactive exporter yields between batches. A single expensive API call can exceed that time slice.

The package declares Unity 2022.3 as a minimum. The actual validation editor was 6000.3.8f1. SYNCOLLAPSE is independent of Unity Technologies.
