# SYNCOLLAPSE Atlas Companion 1.3.0 Preview 1

Optional local exchange for SYNCOLLAPSE Atlas. Use Unity Package Manager **Install package from disk** with a stable copy of this directory. The declared minimum is 2022.3. Validation used Unity 6000.3.8f1 on Windows x64. Work in a trusted project. Never install a package into a project you do not control.

## Tools → SYNCOLLAPSE Atlas

- **Export asset snapshot** produces `Library/SyncollapseAtlas/export-v1.ndjson`. Import from Dependencies in Atlas. Cancel through Unity Progress. A canceled run preserves the previous snapshot.
- **Build** can export the last available report, opt into future post-build captures or build the active Windows x64 target with details. Incremental builds may lack the per-asset contribution list. A separately authorized full rebuild clears cached build results. Neither the passive hook nor an export changes project settings. Already installed, compatible Addressables layouts can be converted on request.
- **Memory** can export an inventory or record counters in Play Mode. Optional object inventories can pause a frame. A development player records only if launched with `-atlas-record-seconds N` (1 through 3600). Add `-atlas-inventory` for object lists. Find those files in `Application.persistentDataPath/SyncollapseAtlas`. The recorder is compiled out of release players.
- **Optimization → Review request...** reads an unexpired change or rollback JSON from Atlas. Check the files, Git state, platform, overrides, quality and risks. Approval can modify importer sidecars and invoke project postprocessors. Use **Optimization → Español** for the Spanish review UI. Afterward, check the receipt inside Atlas.
- **Show local reports** opens the local exchange folder. Preserve `transactions`, `receipts` and Atlas recovery copies. If interrupted, use **Optimization → Recover interrupted request...** with the matching transaction's `request.json`. Never clear Library during recovery.

## Performance and usage

In **Performance → Record frames**, choose 1–3,600 seconds. Record in Play Mode, or schedule with a delay and keep the window open. A scheduled recording waits for active Play Mode. Use **Stop and save** and wait for the file name. Atlas keeps the stream open through background publication. Stopping Play Mode or quitting during a save can require a final bounded wait. A partial `performance-*.live` is not a completed recording.

Start a trusted Development Build with `-atlas-performance 60` and use its `Application.persistentDataPath/SyncollapseAtlas` folder. In Atlas connect to the matching folder before recording finishes, or import a finished `performance-*.json` file. The local desktop reader can reconnect while the stream exists. There is no public listener. Use a private local folder. Other accounts or programs with write access can falsify reports.

The frame recorder is distinct from the Memory recorder. Recorders are omitted from non-development players. Frame Timing Manager data, native memory, draw counters and timings depend on hardware, build flags and Unity. A missing sample remains unavailable. The custom marker field expects the name of an already registered timing marker. Object inventories and profiling can influence performance. Measure your own workload both ways.

For optional runtime evidence, reference `SYNCOLLAPSE.Atlas.Runtime` from your assembly if necessary and call the hooks on the Unity main thread. Record a successful load after it happens. Use a project-relative path. Never include player data, credentials or full local paths.

```csharp
#if !ATLAS_DISABLE_COMPANION && !ATLAS_DISABLE_PERFORMANCE && (UNITY_EDITOR || DEVELOPMENT_BUILD)
if (loadedClip)
    Syncollapse.Atlas.AtlasUsage.Loaded("Assets/Audio/Docks.wav", loadedClip);
Syncollapse.Atlas.AtlasUsage.Event("Entered docks", loading: true);
#endif
```

Use `shader: true` for a known shader marker or omit both flags for a note. Editor observations can include the GUID and local file ID. A development player can use the supplied logical path. A captured marker only records what your code reported. Atlas cannot intercept every dynamic loader.

## Import events, quarantine and LODs

- **Automation → Report asset imports** opts this editor and project into a bounded local import feed. Untick it to stop. `Library/SyncollapseAtlas/imports` contains up to 16 recent batches with possible overflow. This is separate from changes detected by the desktop filesystem watcher. Rules require Atlas to stay open. Only enable rules you have reviewed.
- **Optimization → Coordinate asset quarantine...** coordinates an already reviewed Atlas request. Save the project, stop playback and check the code, files and operation. Approval temporarily defers automatic refresh and assembly reload. Leave the editor idle until Atlas releases the short lease or it expires. Recheck imported files and references. File recovery lives in Atlas **Asset Intelligence → History**. If uncertain, close Unity and review the verified copies before taking another action.
- Optional `.atlaslod` import uses a ScriptedImporter. In a trusted test project, copy a verified `Model.atlaslod` to an unused path under Assets. Inspect the generated LODGroup, mesh subassets, base colors and supported textures. Screen-relative heights come from the export. Distances are preview aids. Review shaders and ensure the material renders under the active pipeline. The package does not install shaders, change platform settings or assign a prefab to a scene automatically.

## Turn features off

- Define `ATLAS_DISABLE_PERFORMANCE` to omit the frame writer and its editor window. Usage methods remain callable with empty bodies. If the compiler still includes the call, arguments can still be evaluated. Use compile guards around expensive expressions. Memory recording, other editor tools and the LOD importer remain available.
- Define `ATLAS_DISABLE_COMPANION` for the relevant build targets to exclude both companion assemblies using [assembly definition constraints](https://docs.unity3d.com/6000.3/Documentation/Manual/class-AssemblyDefinitionImporter.html). Guard calling code and assembly references too. This also removes the custom LOD importer. Preserve independent model exports and migrate dependencies before disabling it or removing the package. Never do this while an operation or recovery is pending.
- The declared minimum is a compatibility target. The validation records list the actual editor, player and platform tested. See Unity's [timing API](https://docs.unity3d.com/2022.3/Documentation/ScriptReference/FrameTimingManager.html), [recorder handles](https://docs.unity3d.com/2022.3/Documentation/ScriptReference/Unity.Profiling.LowLevel.Unsafe.ProfilerRecorderHandle.html) and [editor update](https://docs.unity3d.com/6000.3/Documentation/ScriptReference/EditorApplication-update.html) for platform details.

## Privacy and scope

The editor writes local records without opening sockets or starting a server. Reports and logs can contain private project details. Treat all paths and IDs as sensitive. Session samples, importer settings and relations describe the time of observation. Dynamic references and later edits can be missing. See the installed Atlas guide, `ENGINEERING-FORMATS.md` and `ADVANCED-FORMATS.md` for API contracts and limits.

SYNCOLLAPSE is independent of Unity Technologies.
