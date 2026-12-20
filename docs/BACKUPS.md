# Local backups and recovery

Close Unity and pause file writers. A live filesystem can change between reads. Atlas checks each source file's size and UTC modification time and compares the final tree to the original enumeration. It cannot freeze other applications. Take a second independent full copy before risky work.

1. Open **Backups → Project history**. Choose a folder outside all projects and Atlas's local state. A private folder on another local disk is recommended. Packs are unencrypted and can include private code, credentials stored in project files and local Git configuration.
2. Choose what to include. By default Atlas omits the root Library, Temp, Logs and obj directories. Folders with those names under Assets are included. Turn on **Include generated caches** for a complete copy including those directories. Leave **Include local .git** checked to copy ordinary local Git history. Uncheck it when the project has a root .git pointer into another worktree. Atlas refuses to follow links, junctions or linked Git control files. A submodule containing a .git pointer requires a standalone checkout.
3. Choose **Full backup** and review the source, destination and exclusions. This produces a self-contained GUID-named **.atlas** file. Its logical size is the sum of file lengths. Pack size includes the index. The application reopens and verifies every payload before marking it verified. A locked or unreadable source fails the backup.
4. Choose **Incremental** in the same folder to write only changed or new file contents. The latest verified pack for this project and folder is the basis. Each same-size candidate is hashed again. A new manifest describes all current files and empty directories. A deleted file is absent from the new restore and preserved in the older snapshot.
5. Select a row to browse or filter its files and check the manifest and file hashes. **Required packs** lists other .atlas files that contain referenced payloads. Keep them together with their original names. Moving a group is supported through **Open backup**. Do not discard older packs unless a new full backup has been verified independently.

## Restore and portability

Use **Open backup** on a fresh Atlas installation, even without a project catalog or the original disk. Only open packs from a trusted source. Atlas checks structure, paths, counts and SHA-256 hashes. These are integrity checks. They cannot establish who produced an archive. Imported backups appear under **Opened from disk**. External backup files are never executed.

- **Restore project** asks for a parent and a new directory name outside known projects and Atlas data. A new sibling beside a pack is allowed. Restore and verification happen in a temporary sibling. The name is published only after all file bytes have been read back successfully. Choose **Register restored project** to add it to the catalog. It is not launched automatically.
- **Restore file** uses the same safeguards for one selected file. It does not silently replace the original or restore the sidecar. Restore both the asset and the matching .meta separately if needed. Use Unity's asset workflow to reconcile them.
- If you suspect corruption, choose **Verify** before restoration. Atlas checks the manifest against the stored local receipt and rereads all referenced payloads. Missing or damaged data causes a failure. Reunite the original packs or switch to an earlier verified copy.

## Interrupted operations

The SQLite operation log is stored before copying. If a process exits unexpectedly, in-progress rows become interrupted at the next startup. Atlas never reports these as successful.

| Condition | Recovery |
| --- | --- |
| Complete .atlas.partial with a sealed manifest | Select the interrupted row and use **Verify or recover**. After all checks pass, the file can be published without overwriting an existing pack. |
| Incomplete data without a manifest | A partial pack is unusable. Preserve the source and earlier snapshots. Correct locks, permissions or disk space, then start a new backup. |
| Interrupted restore | The partial sibling is named **Atlas-Restore-** followed by the operation ID and **.partial**. Keep it separate. Repeat the restore and verify the result before manually discarding any incomplete copy. |
| Process stopped after final rename | Verify the published pack. If a restored directory was already published, inspect it and use a fresh name for any new restore. |

Atlas never automatically removes failed directories or expires old backups. Quarantined cache files are managed separately under Diagnostics. Preserve the local data directory if you need those recovery records.

## Format v1 and limits

Little-endian **SYNATLS1** header plus a 16-byte pack ID, uncompressed file extents, a bounded binary manifest, a 64-bit manifest start, a SHA-256 digest of the manifest, and an **ATLSEND1** trailer. The manifest stores the identity, project folder name, Unity version, UTC time, options, relative paths, types, modification times, owning pack IDs, offsets, lengths and SHA-256 digests. Full packs cannot reference external extents. A referenced file must have a GUID filename in the same local directory. Readers reject traversal, unsupported names, duplicate paths, missing parents, overlaps and out-of-bounds ranges. See [ArchiveFormat.cs](../src/Atlas.Backups/ArchiveFormat.cs) in the source distribution.

Limits are two million directory and file records per snapshot, a 384 MiB manifest, 4,096 referenced packs and six concurrent input handles. The format preserves the ordinary data stream, hierarchy and modification times. NTFS ACLs, alternate streams, hard-link identity, sparse allocation, encrypted storage attributes and filesystem snapshots are outside this format. Sparse files take their logical size when packed. Store packs on a private disk with sufficient space. No cloud replication or automatic retention is included.
