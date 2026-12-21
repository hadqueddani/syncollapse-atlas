# Privacy and local data

**SYNCOLLAPSE Atlas 1.3.0 Preview 1 · 21 December 2026**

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
| `engineering.sqlite3` and SQLite side files | Imported captures, file and object names, digests, identifiers, scene edges, budgets, selections, device profiles, exclusions, recommendations retained in plans, request paths and transaction evidence |
| Engineering history and comparison cache | Performance samples, hardware and scene details, observed resource loads, snapshot paths and hashes, timestamps, source references, analysis results, automation rules, decisions, authorizations and logs. Comparing media or geometry can stage private files and sidecars locally. |
| 3D jobs and outputs | Input paths, related assets, geometry measurements, recipes and history. Output folders can include original textures, names, models and inspection reports. |
| `Recovery/Smart` under the workspace | Verified source files, sidecars, generated files and plan data needed for undo. These can include private assets and code. |
| Unity project, `Library/SyncollapseAtlas` | Asset snapshot, optional build and inventory reports, Play Mode observations, optional import events, coordination records, receipts, metadata backups and importer transactions. Enabling automatic build recording persists an Editor preference for this project. |
| Development player, `Application.persistentDataPath/SyncollapseAtlas` | Session JSON when started with the explicit recording argument. It may include object and scene names, counters and object identifiers. |
| Selected output folders | Build outputs, Unity Editor logs, full or masked reports, profiles, raw captures and change or undo requests. Keep logs and requests private. |

Atlas does not upload these files. Masked engineering reports replace sensitive labels, identifiers and paths with aliases valid inside one report. They still contain technical configuration, statistics, dates and sizes. Review the actual output before sharing. Raw capture JSON, request files, profiles, archives and logs do not receive that masking. Other applications, sync folders and recipients have their own privacy rules.

AssetOptimizer reports can include full source, destination and backup paths, hashes, metadata and recipe details. Inspect these files before sharing. Media files can retain identifying metadata. The strip option only removes supported tags. CPU, working-set and GPU counters are sampled locally. The bundled FFmpeg build has networking disabled and accepts file and pipe protocols. Custom tool overrides run under the signed-in Windows user.

Asset previews, text differences and command results are shown in memory. Files may be read to compute hashes, parse metadata, preview media or verify backups. Backups include actual file contents and can contain secrets, scripts, Git history, local configuration and credentials already present in those files. The catalog, exports, backups and recovery data are **not encrypted by Atlas**. Protect their locations with operating system permissions and appropriate storage protection. A display, clipboard history or screenshot can expose the same data to other people or applications.

## When data can leave this computer

- Git inspection requires trust in a local repository. An explicit fetch, pull or push uses the configured Git installation and origin. Push can transfer source, history and LFS objects. A commit records author name and email, including any values supplied for a single commit. Your credentials are handled outside Atlas. Atlas provides no password store.
- Git hooks, filters, credential managers, Unity Editor, Package Manager, alternative FFmpeg installations, associated document viewers, browsers, Windows and any sync software you use have their own behavior. Even local Git commands can invoke configured helpers. Only use trusted projects and tools. Avoid cloud-synchronized paths if you want strictly local storage.
- Choosing a link to vendor documentation or a source repository can contact that site through your browser. The offline manual loads without third-party scripts, external media or a remote font.

## Your controls

Open **Settings → Local data → Show in Explorer** to locate the active catalog. Archive hides a project while retaining its record and scan data. Rescanning refreshes the latest index and clears old check results. Summary history and operation records persist locally. Analysis caches and temporary comparison files have size and age settings. Imports and snapshots have their own retention controls. Check them separately. Clearing a local record leaves external files, archives and recovery data in place. There is no cloud recovery service.

Enabled rules can read files, create local reports or copies and start other permitted jobs while Atlas is running. Review the enabled projects and pause the rules before maintenance. Recording and import reporting in Unity have independent controls. Close or disable them there as well.

Before retiring a workspace, restore any needed recovery files, verify backups independently, close the application and keep a private copy of the entire data directory. Removing that directory manually resets the catalog and preferences and permanently discards any remaining recovery copies there. Backups, exported media, editor snapshots, restored files, demo projects and other copies are separate. Manage those where you stored them. Windows Installer maintains its own registration and shortcut for the installed edition.
