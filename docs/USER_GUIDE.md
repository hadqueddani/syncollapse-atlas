# Work with Atlas

Atlas manages local Unity projects. Choose the active project at the top, select a workspace on the left and inspect the current selection on the right. The bottom line shows the project path, version and indexed size. During a job, a progress line shows real counts or the current step. You can navigate while a scan runs.

## Try the included project

1. Choose **Create demo copy** on Overview or Projects. Select a local parent outside your projects and enter a new folder name. Atlas verifies each copied file, registers the copy and runs a scan. No Unity installation is needed.
2. On **Overview** select the largest asset. Open **Assets** and search for `Tide.png`. Select the image to see its preview and GUID. Expand **.meta**. Try `Signal pair.wav` on a computer with an audio device.
3. On **Dependencies** select `Signal Harbor.unity` and follow `North Light.prefab`. Filter the links to **Scripts** to locate `HarborBeacon.cs`. The opposite column shows who references the current file.
4. In **Diagnostics → Duplicates**, run **Find duplicates**. Select the result and choose **Show matching files**. The two PNGs intentionally have identical contents and distinct Unity GUIDs. Leave both intact.
5. Close Unity if open. Choose **Backups → Full backup** to a separate local folder. Select the verified row, choose **Restore project**, pick a parent and enter a fresh name. **Register restored project** lets you inspect the copy.
6. Open **Build Analyzer → Load Signal Harbor reports**. Try the build comparison, Play Mode transition and texture simulator in the next chapter. Existing demo copies from older releases do not contain this material. Create a new copy alongside yours.

## Projects

**Add project** registers an existing root. Point to the folder containing Assets and ProjectSettings. **Find projects** searches a selected parent and shows candidates for approval. Discovery stops at a project root. Register a nested project separately if needed. Discovery skips Atlas staging folders for incomplete copies and restores. Place an empty `.atlasignore` file in a folder to omit that whole subtree from discovery. Atlas never reads commands or patterns from it. You can still add your own projects explicitly. An incomplete project with recognizable markers can still be inspected.

Use the context menu or inspector to mark a favorite, edit comma-separated tags, copy the path, reveal a folder, rename, duplicate or archive. **Set active project** or a double click selects a project. **Open in Unity** requires confirmation and an installation matching `ProjectSettings/ProjectVersion.txt`. Atlas never chooses a newer version on your behalf. Unity itself can run scripts and change project files. Only open a trusted project. Recent entries track launches requested through Atlas.

- **Rename** changes the folder on disk. Close the editor and other writers. Check external shortcuts and local packages afterwards. Atlas refuses a rename that overlaps another registered project.
- **Duplicate** copies to a new sibling staging area, rereads each copy to verify its hash, checks the source tree again and publishes a new folder. Pause other writers throughout the copy. Changes that preserve both file size and modification time may escape the final metadata check. It excludes root Library, Temp, Logs, obj, .vs, .git and UserSettings directories and the root .git pointer. Use a full backup if you need history or generated caches.
- **Archive** hides the catalog entry. Use **Archived → Unarchive** to bring it back. Project contents stay in place.

Version, inferred pipeline and Git detection are based on local files. A package does not establish which pipeline each quality level uses. Check the optional editor snapshot for the active pipeline. Run a scan for indexed size and the latest observed source modification. Changes outside Atlas need a refresh.

## Assets and storage

Select **Scan project** or **Rescan**. Scans enumerate file metadata, reuse unchanged records by canonical relative path, length and UTC modification time and only parse changed supported content. A tool that changes bytes while preserving both size and time can require **Storage → Rebuild index**. Scanning live projects can encounter locks or concurrent edits. Check read issues and repeat after closing Unity.

**Assets** combines the folder tree with scope, name or path, category, ordering and a subfolder toggle. Choosing a scope searches from the project root. Selecting a folder narrows the view to its branch. The first toolbar button hides the tree. The list pages 250 files and the grid pages 60 thumbnails. Clear the search box and any size or hash filter badge to widen a report drill-down.

- Select a file to preview its content and inspect metadata. The inspector can copy the GUID and paths. **Related files** shows same-folder name matches. Use Dependencies for reference evidence.
- Images include PNG, JPEG, BMP, GIF and WebP where the decoder supports them. The inspector bounds the preview to 640 pixels, uses the first frame and skips inputs over 96 MiB or an excessive decoded size. Thumbnails have stricter limits. Text displays up to 32,768 characters. Sidecar previews show up to 16,384 characters.
- Play supported PCM or float WAV and MP3 files under 256 MiB using Windows audio. Press **Space** to play or stop a selected supported clip. External opening requires confirmation. Use Explorer for programs, installers and executable scripts. File associations can run software. Open only trusted data.
- **Export optimized copy** writes a new file outside the project. PNG output has a 1,024 pixel maximum edge. With the included FFmpeg engine, supported streamable audio becomes Ogg Vorbis and video becomes VP9 WebM with optional Opus audio and at most 720 pixels in height. Some containers require seeking and cannot be read over the restricted pipes. Review quality, transparency, size, orientation and metadata before importing a copy. A conversion can increase size.

**Storage** uses logical file lengths, including source, generated data, .git and metadata. This differs from physical allocation on compressed, sparse or hard-linked storage. Click directory or category blocks, bars and file rows to browse the indexed files. The directory map shows the 24 largest root entries when necessary. The heavy-folder list includes descendants so its bars can overlap in coverage. Switch to categories for a disjoint breakdown.

Run a second scan to compare project size, file count and generated data. The history plot and comparison selector display up to 180 recent scans. Historical points are summaries. File navigation uses the latest published index.

## Diagnostics and optimization

Rescan after changing files or thresholds. A new scan clears earlier check results. Run each tab to populate its results. Select an item to see the cause, impact, confidence, recommended action and a potential saving when measurable.

- **Project checks** looks for missing sidecars, duplicate GUIDs, unresolved GUID references, invalid package data, size limits, paths, incomplete projects, access issues and suspect Git rules. Missing package cache data or an unresolved GUID can have a legitimate explanation. Confirm in Unity.
- **Optimization** identifies large source files, large media, temporary-looking files and potential cache savings. Estimates are upper bounds. Do not add overlapping groups.
- **Duplicates** reads same-length nonempty source files, excluding .meta and generated paths, and groups SHA-256 matches. Distinct GUIDs can make identical bytes necessary. Atlas never removes duplicate sources or rewrites metadata.
- **Recovery** supports explicit review of up to 2,000 indexed files at a time from root Temp, Logs, obj or Library/ShaderCache. It excludes .meta and Unity's lock. Close Unity, inspect every listed path and review the total and consequences. Cancel if any generated folder contains work you need. After confirmation Atlas verifies all recovery copies before it removes any reviewed source path. It leaves directories in place. Rebuilding caches can slow down a subsequent editor launch.
- Choose **Restore** to recover available verified payloads with no replacement of differing files. **Purge copies** requires a separate permanent deletion confirmation. Disk use on the same volume only falls once recovery copies are purged. Check the project and an independent backup first.

## Shortcuts and preferences

Drag the divider to resize the inspector. With the divider focused, the left and right arrows resize it in 16-unit steps. Available space limits the width. Atlas remembers the chosen width and the manual sidebar preference across restarts. A narrow window may collapse these panels automatically. On small displays the inspector opens over the workspace. Hide it with Esc or Ctrl+I to reach the controls underneath. If a page is taller than the window, use its outer scrollbar to reach the remaining controls.

| Key | Action |
| --- | --- |
| Ctrl+1 through Ctrl+9 | Overview, Projects, Assets, Storage, Dependencies, Version Control, Backups, Diagnostics, Settings |
| Ctrl+Shift+1 through Ctrl+Shift+3 | Build Analyzer, Memory Analyzer, Smart Optimization |
| Ctrl+Shift+T | Switch between Tools and Workspace |
| Ctrl+Shift+4 through Ctrl+Shift+8 | Performance, Asset Intelligence, Project Diff, Automation and 3D models |
| Ctrl+K | Search commands, then use arrows and Enter |
| Ctrl+F | Search tools, projects, files, recordings, snapshots and rules. Prefix with `>` inside AssetOptimizer |
| Ctrl+O | Register a project |
| Ctrl+I | Toggle the inspector, including when hidden automatically in a narrow window |
| Ctrl+B | Toggle compact sidebar |
| F1 | Open the offline manual in the current language |
| F5 | Refresh the active view. In Assets or Storage this starts a scan |
| Esc | Cancel an active job or dismiss a dialog |
| Tab, Shift+Tab, arrows, Enter | Move through controls, choose a row and activate a selection |

Set language, light or dark theme, trusted executable paths, backup directory and thresholds in **Settings** and choose **Save**. The default thresholds are 50 MiB for a large file and 100 MiB for a Git size warning. Match the latter to your repository rules. Size warnings apply even when a file may be ignored or handled by LFS.
