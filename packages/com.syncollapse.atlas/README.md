# SYNCOLLAPSE Atlas Companion 1.2.0 RC 1

Optional local exchange for SYNCOLLAPSE Atlas. Use Unity Package Manager **Install package from disk** with a stable copy of this directory. The declared minimum is 2022.3. Validation used Unity 6000.3.8f1 on Windows x64. Work in a trusted project. Never install a package into a project you do not control.

## Tools → SYNCOLLAPSE Atlas

- **Export asset snapshot** produces `Library/SyncollapseAtlas/export-v1.ndjson`. Import from Dependencies in Atlas. Cancel through Unity Progress. A canceled run preserves the previous snapshot.
- **Build** can export the last available report, opt into future post-build captures or build the active Windows x64 target with details. Incremental builds may lack the per-asset contribution list. A separately authorized full rebuild clears cached build results. Neither the passive hook nor an export changes project settings. Already installed, compatible Addressables layouts can be converted on request.
- **Memory** can export an inventory or record counters in Play Mode. Optional object inventories can pause a frame. A development player records only if launched with `-atlas-record-seconds N` (1 through 3600). Add `-atlas-inventory` for object lists. Find those files in `Application.persistentDataPath/SyncollapseAtlas`. The recorder is compiled out of release players.
- **Optimization → Review request...** reads an unexpired change or rollback JSON from Atlas. Check the files, Git state, platform, overrides, quality and risks. Approval can modify importer sidecars and invoke project postprocessors. Use **Optimization → Español** for the Spanish review UI. Afterward, check the receipt inside Atlas.
- **Show local reports** opens the local exchange folder. Preserve `transactions`, `receipts` and Atlas recovery copies. If interrupted, use **Optimization → Recover interrupted request...** with the matching transaction's `request.json`. Never clear Library during recovery.

The editor writes local records without opening sockets or starting a server. Reports and logs can contain private project details. Treat all paths and IDs as sensitive. Session samples, importer settings and relations describe the time of observation. Dynamic references and later edits can be missing. See the installed Atlas guide and `ENGINEERING-FORMATS.md` for API contracts and limits.

SYNCOLLAPSE is independent of Unity Technologies.
