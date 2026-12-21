# Troubleshooting and recovery

**Preserve the source first.** Stop other tools writing the project. Do not regenerate sidecars, reset Git, delete partial files or merge directories while investigating. Record which operation was running. A verified, independent full backup provides a useful comparison.

## Startup and data

- **Already running.** Return to the window using this catalog. The file `session.lock` is exclusively held while the application is open. Its presence by itself after a restart does not indicate a live instance.
- **No window or no catalog.** Check that the folder is writable and that you extracted all files. Locate `operations.log` in the data folder. In the installed edition that is `%LOCALAPPDATA%\SYNCOLLAPSE\Atlas`. For portable builds use `Data` beside the program. Preserve the whole folder with the application closed. SQLite side files may contain committed changes. Never open a newer schema in an older build.
- **Damaged catalog.** Keep a private copy of the data folder including Recovery. Start a separate fresh portable copy. Register your project directories again or open a trusted .atlas pack. A new catalog cannot infer the correspondence between arbitrary recovery payloads and old projects. Preserve the original database, batch.json and payloads for recovery.

## If an operation stops

| Operation | What to do |
| --- | --- |
| Scan or diagnostic | Cancellation discards an unfinished index transaction. Keep the previous complete scan and run it again when locks or permissions are resolved. A completed scan with read issues can exclude paths. Inspect Diagnostics. |
| Duplicate or demo | An incomplete sibling named `.atlas-copy-….partial` may remain. A fully published copy may exist even if catalog registration stopped. Verify its contents before registering it. If in doubt start again with a fresh name. |
| Rename | The journal is `rename-<id>.json` in local data. Startup reconciles the catalog when the original path is absent and the new project can be read. Atlas never moves the project during this startup check. If both or neither path exists, compare the folders and a backup before any manual action. |
| Cleanup | Inspect **Diagnostics → Recovery**. The project can contain a mixture of original and already moved files. Keep the complete Recovery folder. Restore available verified copies with the editor closed. Existing differing files stop restoration. Do not purge until you have checked both copies. |
| Export | The original is retained. Check the selected destination, tool path and format. Pipe input requires a streamable file. An interrupted process may leave a hidden-name .pending file. Retry with sufficient disk space. |
| Backup | Check **Backups** for the affected operation and required packs. A sealed pending pack may be verified and published. An incomplete manifest requires a new backup. |
| Restore | Inspect the destination and any `Atlas-Restore-….partial` sibling. Use a fresh name for the next restore. Only use an independently verified result. |
| Git | Inspect status, history and the remote before retrying. A canceled operation may already have committed work, transferred objects or updated a branch. Atlas does not discard changes, automatically remove locks or undo a remote operation. |

If a project folder moved outside Atlas, add the correct current folder and archive an obsolete listing after checking the new one. Existing backup records remain associated with the earlier catalog entry. A trusted pack can also be opened from disk.

## Interrupted optimizations and captures

Close the other writers before recovery. Preserve the complete Atlas workspace, the project and `Library/SyncollapseAtlas`. A desktop restart marks in-flight local changes as interrupted and cancels unapproved preparations. It preserves pending Editor receipts. Select **Smart Optimization → History**. Inspect **Journal** and the recovery folder before restoring a path or the remaining files. Verified content wins over names. Move any newer conflicting file to a safe location yourself before deciding which copy to keep.

Use **Optimization → Recover interrupted request...** inside Unity only for the corresponding interrupted transaction. The transaction copy of `request.json` belongs under `Library/SyncollapseAtlas/transactions`. Recovery checks transaction identity and available metadata. If it cannot determine a safe state, keep all evidence and restore a separate full backup. Never replace a sidecar from another project. Resolve the Unity receipt in Atlas and refresh the inventory before another plan.

If no receipt exists after the two-hour window, close the Editor and recheck the result. Atlas can close an expired request only after confirming the prior file hashes and absence of a pending transaction. An interrupted import never implies success. A detached build can still be writing its output. Wait for Unity to finish before inspecting that directory. Export a fresh capture when a file is truncated or reports an unsupported version. A report that lacks packed data can still describe the output. Use an explicitly authorized full rebuild for more detail.

## If an engineering tool stops

- **Recording**. The active writer uses `.live` until publication. Reconnect to a running producer or wait for the final JSON. A partial stream lacks a verified footer. Preserve it for troubleshooting and record a new session.
- **Usage and quarantine**. Preserve the vault and the matching `.meta` records. Use the transaction history to undo the reviewed pairs. Close the editor and recheck paths after a coordination timeout. Never manufacture a replacement GUID.
- **Project Diff**. Reopen the inputs after a cancelled comparison. A snapshot stores metadata. Use a verified backup for recovery, then restore into a new folder. Keep comparison files private, including temporary files left after a crash.
- **Automation**. Pause the affected rules. Inspect each recorded step, outputs and pending reviews before retrying. A backup, notification or file copy can already have completed when a later step fails. Recheck the project after losing filesystem events.
- **3D queue**. Check history and the source, sidecars and destination. Preserve partial output separately and retry to a fresh directory. Reopen the exported mesh and check texture paths, normals, dimensions, animation requirements and LOD transitions in the target viewer.

## Why a file is missing

Local scans reject symbolic links, junctions, unsupported names, network roots and inaccessible paths. Incomplete projects can be inspected when enough markers remain to identify them. An empty inspector may mean the file is binary, too large for preview, changed since indexing or unavailable. **Rebuild index** forces a new read when another tool has preserved both length and modification time. No dependency report can prove that it is safe to delete a source asset.

## Media conversions and replacements

After a crash, open **AssetOptimizer → History** and inspect the affected rows. Jobs caught during processing or publication stay interrupted. If the published bytes match a recorded result, check the destination before choosing to retry. Atlas never restarts a replacement by itself.

1. Keep the source, its Unity `.meta` sidecar and the full Atlas data folder. Close Unity before working on copies.
2. For a replacement, select the row and use **Recover original copy**. Choose a separate local directory outside the project. Atlas checks the backup against the recorded original digest and publishes a new file without overwriting another.
3. Compare the files and verify the expected importer and GUID before making any project change. A backup of one asset cannot restore unrelated project edits.
4. If recovery cannot read the journal, retain `optimizer.sqlite3`, its sidecar files, `OptimizerDamaged-*` and `OptimizerRecovery`. Do not delete a folder to make a warning disappear. Use a copy of the data for investigation. A newer database schema requires a compatible version of Atlas.

The queue records the identity of its temporary output. Cleanup can leave a file for manual review if it is locked or its identity changed. A pending file alone cannot prove success. In particular, do not remove another application's pending files based on a filename pattern.
