# Build, memory and optimization

Use **Ctrl+Shift+1** for Build Analyzer, **Ctrl+Shift+2** for Memory Analyzer and **Ctrl+Shift+3** for Smart Optimization. The three share the active project and local evidence. **Ctrl+I** opens the inspector. **Ctrl+K** lists the commands for the current page. Use Tab and Shift+Tab between controls, arrows in a list, Space to mark a row and Enter to open it. Expand the inspector or hover a shortened value to read the full entry.

## A repeatable Signal Harbor exercise

1. Use **Create demo copy** and select the copy. In **Build Analyzer**, choose **Load Signal Harbor reports**. Atlas checks the packaged files and asks before importing nine historical captures of builds and memory plus four performance recordings. These came from a purpose-built test project on Windows with Unity 6000.3.8f1. No editor is needed to explore them.
2. Open the Station development build at about **149.57 MiB**. Select `Tidal chart.png` in the treemap. The reported packed contribution is 11,184,952 bytes. Open **Scenes** to inspect consumers. A source file can be much smaller than its pixels in a player.
3. Compare that build with the later Station build at about **139.42 MiB**. The chart falls to 699,276 packed bytes. The entire player loses 10,644,304 bytes. The change also included a mesh and an audio import override. The Harbor player uses a different scene set.
4. In **Memory Analyzer → Estimates**, use the Windows inventory and select **Estimate**. Mark the chart, open **Simulator**, set the maximum edge to 2048 and format to BC3. Inspect the mip rows, then reset the scenario. Try **Measurements** and choose the Editor recording that switches from Signal Harbor to Tidal Station. Compare that session with the development player separately.
5. In **Smart Optimization**, run **Balanced**. Inspect the oversized chart, select it and choose **Review plan**. Compare **All selected** with **Executable**. Export a masked HTML report. Stop here to finish the exercise without making importer changes.

## Register and compare outputs

Select the intended project before importing. **Import JSON** accepts one or more Atlas v1 build or bundle captures. Verify the target, version, scene set, configuration, capture time and source in the inspector. Manual association lets you examine historical captures from a different folder. Only associate evidence that belongs to this project.

**Analyze folder** registers an existing output directory outside the project. Optional SHA-256 reads contents to detect equal-size changes and exact duplicates. A folder records observed files at inspection time. It cannot reconstruct packed assets, product installation size, transfer size or compiler duration. A partial Unity report may still include useful file and graph information.

- **Composition** switches between output files, reported packed contributions and bundles when available. Choose the treemap, largest first or folder view. The map shows up to 14 leading matches. Shares refer to the entire selected metric. Click a category or delivery group to filter and click again to clear. Select a tile for details. Open the source or its current dependency graph only when a matching project path exists.
- **Scenes** follows available direct edges. The inclusive total counts reachable paths once in that scene. Exclusive bytes use only paths unique to it in the reported graph. Scene totals overlap. Untraced usage and dynamic loading need separate investigation.
- **History** lets you pick a baseline and mark multiple other captures. Use **Compare selected**, choose the comparison, then switch between resource, category and link changes. Examine warnings about coverage, version, platform and configuration before blaming a regression on an asset. A missing metric cannot establish removal.
- **Budgets** accepts optional MiB limits for output, individual files, bundles and categories, plus percentage growth from the baseline. Clear a field to remove the limit. Categories use packed contributions when available, then output or bundle data. Saving a limit does not change a build.
- **Bundles** separates local, remote and unclassified sizes. Use group and delivery filters, then inspect member lists, repeated owners and external dependencies. Identical members can have different settings. Only identical payloads with compatible file fingerprints support byte-for-byte duplication. Check the actual delivery pipeline before assigning installed cost.

## Capture a build with Unity

Install a copy of **Extras/com.syncollapse.atlas** from disk in a trusted project. The companion menu is **Tools → SYNCOLLAPSE Atlas**. **Show local reports** reveals `Library/SyncollapseAtlas`. Copy important captures elsewhere before rebuilding Library. A fresh export does not replace historical results in Atlas.

- Use **Build → Export latest build** if Unity still holds its report. **Record future builds** opts the current project into post-build export on this machine. Toggle it again to stop. This hook does not change build settings.
- **Build → Build Windows x64 with details...** uses enabled scenes and the current development setting. Select Windows x64 in Unity beforehand. Choose a new destination outside the project. **Incremental** may omit cached asset contributions. **Full rebuild** asks separately before Unity discards cached build results. It takes extra time and space. Either route requests detailed evidence. Check the actual coverage after importing.
- From Atlas, close Unity and use **Ctrl+K → Build Windows x64 with Unity**. This requires the matching editor, a trusted project with the current companion and the Windows target already active. Review the editor and output paths, build mode and cache warning. Project scripts and postprocessors can run. An isolated output folder contains the player, JSON and Editor log. Keep the log private. Cancellation requests an early stop. A build already in progress can finish after Atlas stops waiting.
- For Addressables with a compatible BuildLayout API already installed, use **Build → Export Addressables layout...** on an existing layout. Custom bundle pipelines can call `AtlasBundles.Export` with a manifest and known membership. Import the converted Atlas JSON. No additional Unity package is installed by Atlas.

## Estimate, measure and simulate

**Estimates** combines the index with available file and importer evidence. For more precision use **Memory → Export imported resources** in the companion, then **Import inventory** in Atlas. Re-export after changing files, import settings or targets. Check the method, format, confidence, known totals and unknown counts. A stale item cannot authorize an importer change.

**Devices** starts with Windows, Linux, macOS, Android, iOS and Web. Choose a profile, name your own device, set its actual limits and save it. CPU and GPU budgets remain independent even for unified memory. Each model describes a particular configuration. Loading every item concurrently need not resemble a running scene.

**Simulator** accepts multiple marked resources. Change texture dimensions, encoding, mipmaps and readability, or audio representation, channel count, rate and load mode. **Keep** preserves an existing setting. Check the estimated differences, quality, platform support and unknown costs. The simulator does not write project files. Compressed-audio memory needs evidence about the imported representation. Streaming and decoder buffers may be unknown.

**Measurements** reads Atlas session JSON. Keep Editor and development-player data separate. The Editor includes its own workload.

1. Enter Play Mode. Choose **Memory → Start Play Mode recording**. Record counters only, or include start and end object inventories. **Record object inventory** adds an intermediate sample. **Stop and save session** publishes the recording. The Editor limit is ten minutes.
2. To measure a development player built with the companion, launch it with `-atlas-record-seconds 60`. Add `-atlas-inventory` for objects. The allowed duration is 1–3600 seconds. Find the JSON under `Application.persistentDataPath/SyncollapseAtlas` on that device. Copy it to a local folder. These options do not start recording in a production player.
3. Choose **Import session**. Inspect the timeline, peaks, averages, per-scene counters, GC and snapshots. Capture inventories can interrupt a frame. Reported native object bytes are distinct from GPU residency and retained heap size. An object appearing or disappearing is evidence for the observed interval. Repeat a stable workload and investigate sustained growth with profiling tools before diagnosing a leak.

## Prepare a safe optimization plan

**Profiles** contains eleven starting strategies. Change thresholds, restrictions, individual rules and priority weights, then **Save profile**. Use **Export profile** or **Import profile** for `atlas.profile` v1. A profile never grants permission to edit a file. Keep timing protection for music and rhythm projects. Check the selected platform and data sources before running the analysis.

**Review sources** opens the input list. Test captures are excluded by default. **Include test data · read only** enables a comparison exercise. Plans based on test inputs are blocked, even for real files. Choose **Exclude test data** and analyze again before applying a real change. Changing the input set clears the current selection.

**Findings** groups evidence by category. Filter by risk, benefit, execution method or text. Sort by an individual metric or priority. The score rewards modeled savings and confidence and penalizes effort, quality risk and incompatibility. **Ignore finding** suppresses that suggestion. **Exclude file** omits a path from consideration. Use **Exclusions → Include again** to reverse a choice.

Choose **Review plan**. Source, local storage, output, RAM and GPU savings describe different quantities. Atlas combines compatible transformations on each object in order. It leaves unquantified values open. Check conflicts and separate local recovery from Unity operations. Limit each executable plan to 2,000 files. Informational and manual findings remain outside the execution list. A missing reference cannot authorize deletion. Read/Write changes require a separate code review.

## Apply, verify and undo

1. Take a full backup before important work. Close other writers. If Git is detected, review and connect the repository in **Version Control**, resolve conflicts and pending changes to affected paths, then analyze again. Inspect all files and risks under **Review and back up**. Atlas checks project identity, free space, access, index revision and hashes, saves recovery copies and verifies them before requesting final confirmation.
2. **Move to recovery** is limited to eligible generated files. Close the editor first. Originals and GUIDs remain untouched. The project may regenerate caches. Recovery copies consume disk space outside the project.
3. For importers choose **Create request**, save the JSON outside the project and keep the originals, sidecars, project path and platform unchanged. In Unity choose **Optimization → Review request...**. Inspect the exact before and after settings. A Standalone override can affect several desktop targets. A global mesh change affects all targets. Approve inside Unity only after checking Git again. Requests expire after two hours. Never accept a request from an untrusted source.
4. In **History**, choose **Check Unity result**. Atlas reconciles the receipt, source and metadata hashes, GUID, reported reference checks and import errors, then refreshes the index. Inspect **Journal** and **Observed**. Review quality in the game. Use **Build again** or **Compare builds** to link comparable player outputs. Re-record memory to evaluate runtime impact.
5. Use **Restore this file** or **Restore pending files**. Local recovery refuses to replace changed files. Importer undo creates a separate request for review in Unity. Check the new receipt in Atlas. If interrupted, preserve both recovery locations. Use **Optimization → Recover interrupted request...** on the corresponding `request.json` inside `Library/SyncollapseAtlas/transactions`. Resolve discrepancies before retrying. Never clear Library while a transaction is pending.

## Share findings offline

The export button offers HTML, CSV and JSON. A masked report replaces names, paths and identifiers with document-local aliases. Review timestamps, technical configuration and measured values before sharing. HTML opens locally and includes chart summaries, limits and keyboard-scrollable tables. **Capture JSON** retains identifiers for reimport. Keep it, full reports, Unity logs, requests and recovery files private. An analysis report cannot be executed or reimported as an original capture.
