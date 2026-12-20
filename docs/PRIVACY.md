# Privacy and local data

**SYNCOLLAPSE Atlas 1.1.0 RC 1 · 20 December 2026**

Atlas works on this computer without an account. SYNCOLLAPSE Atlas has no embedded analytics, advertising SDK, remote activation, update polling or automatic crash upload. Its catalog, scanner, reports, backup engine and optional Unity exporter use local files. There is no listening network service.

## What is stored

| Location | Contents |
| --- | --- |
| Installed edition, `%LOCALAPPDATA%\SYNCOLLAPSE\Atlas` | SQLite catalog, recent projects opened through Atlas, tags, favorites, settings, chosen executable and backup paths, scans, indexed paths, sizes, UTC timestamps, GUIDs, hashes, graph edges, imported editor details, findings and operation history |
| Portable edition, `Data` beside the executable | The equivalent local catalog, preferences and recovery information. Keep it private. |
| `optimizer.sqlite3` and SQLite side files | Cached paths, file sizes, modification times, metadata, GUID and importer details when present, hashes, recipes, presets, settings, pending jobs, errors and conversion outcomes |
| `OptimizerRecovery` and `OptimizerDamaged-*` | Verified pre-replacement files and preserved damaged optimizer journals. Manually protect and retain needed copies. |
| Local `Recovery` folder | Review manifests and the actual verified copies of generated files moved out of a project. Incomplete operations can leave partial copies. |
| `operations.log` and `operations.previous.log` | Local diagnostic metadata such as UTC time, operation label, exception class and numeric error code. Application logging omits raw exception messages, file contents, command output, remote URLs and passwords. |
| Chosen output locations | Duplicate projects, sample copies, conversions, .atlas archives and restores. A failed operation can leave temporary files or incomplete folders. |
| Unity project, `Library/SyncollapseAtlas` | A manually generated export with local root, editor information, packages, import details and dependencies. Importing it persists a copy of the records in the Atlas catalog. |

AssetOptimizer reports can include full source, destination and backup paths, hashes, metadata and recipe details. Inspect these files before sharing. Media files can retain identifying metadata. The strip option only removes supported tags. CPU, working-set and GPU counters are sampled locally. The bundled FFmpeg build has networking disabled and accepts file and pipe protocols. Custom tool overrides run under the signed-in Windows user.

Asset previews, text differences and command results are shown in memory. Files may be read to compute hashes, parse metadata, preview media or verify backups. Backups include actual file contents and can contain secrets, scripts, Git history, local configuration and credentials already present in those files. The catalog, exports, backups and recovery data are **not encrypted by Atlas**. Protect their locations with operating system permissions and appropriate storage protection. A display, clipboard history or screenshot can expose the same data to other people or applications.

## When data can leave this computer

- Git inspection requires trust in a local repository. An explicit fetch, pull or push uses the configured Git installation and origin. Push can transfer source, history and LFS objects. A commit records author name and email, including any values supplied for a single commit. Your credentials are handled outside Atlas. Atlas provides no password store.
- Git hooks, filters, credential managers, Unity Editor, Package Manager, alternative FFmpeg installations, associated document viewers, browsers, Windows and any sync software you use have their own behavior. Even local Git commands can invoke configured helpers. Only use trusted projects and tools. Avoid cloud-synchronized paths if you want strictly local storage.
- Choosing a link to vendor documentation or a source repository can contact that site through your browser. The offline manual loads without third-party scripts, external media or a remote font.

## Your controls

Open **Settings → Local data → Show in Explorer** to locate the active catalog. Archive hides a project while retaining its record and scan data. Rescanning refreshes the latest index and clears old check results. Summary history and operation records persist locally. Atlas has no automatic retention or cloud recovery service.

Before retiring a workspace, restore any needed recovery files, verify backups independently, close the application and keep a private copy of the entire data directory. Removing that directory manually resets the catalog and preferences and permanently discards any remaining recovery copies there. Backups, exported media, editor snapshots, restored files, demo projects and other copies are separate. Manage those where you stored them. Windows Installer maintains its own registration and shortcut for the installed edition.
