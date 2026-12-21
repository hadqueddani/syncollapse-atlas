# Engineering tools

Start with a registered project or choose **Create demo copy** on Overview. Choose **Tools** above the workspace list or press **Ctrl+Shift+T**. The extra tools share the active project. **3D models** also works with files outside a project.

| Press Ctrl+Shift and | Open |
| --- | --- |
| 1, 2 or 3 | Builds, Memory or Smart Optimization |
| 4 | Performance |
| 5 | Asset Intelligence |
| 6 | Project Diff |
| 7 | Automation |
| 8 | AssetOptimizer → 3D models |

**Ctrl+K** opens the command palette. **Ctrl+F** focuses search. Search for a tool, an asset, a project, a recording title or scene, a saved snapshot or a rule. Opening a rule from search selects it for review. Inside AssetOptimizer the field filters the current workspace. Prefix the query with `>` to search all of Atlas. Use **Ctrl+I** for the inspector, **Ctrl+B** for a narrow rail and **Esc** to cancel the active operation. A name in a capture or a match in a search result never authorizes editing a project.

## Follow a slow frame into a scene

1. In a demo copy, open **Performance**. Choose the development player recording for Marker Run. If the list is empty, load the Signal Harbor reports. Under **Events**, locate `Route0.json`. Open its frame and inspect the scene and draw counters.
2. Choose **Related scene assets**. The recorder observed a load of the route. The material, textures and model reached through the marker prefab have a different kind of evidence. Follow the links to `Breakwater.obj`, then open the 3D tool. The timing alone cannot identify the source of a stall.
3. Open **Project Diff** to compare the current demo against the included 1.2 reference. Inspect the scenes and `MarkerRun.cs`. A metadata snapshot describes a state, while a backup supplies restorable files.
4. In **Automation**, start with an inactive template and simulate it. Check the event, inputs, proposed effects and permissions before enabling anything.

Signal Harbor is an original test project. The bundled Editor and development player frame sessions are real recordings of short, instrumented runs. Hardware identifiers and some names were removed. Performance on your device can differ. A synthetic item is labeled. The sample rules start disabled.

## Record performance

In Unity, install the optional package from the local tarball or its `package.json`. Open **Tools → SYNCOLLAPSE Atlas → Performance → Record frames**. Enter 1–3,600 seconds. For a custom timing counter, enter the exact name of a marker already available to the recorder. Enter Play Mode and choose **Record now**. Alternatively, choose **Schedule in Play Mode**, set the delay before scheduling and keep the window open. An explicit object inventory can itself slow a frame.

In Atlas, choose **Connect → Editor** for the selected project. Unity writes to `Library/SyncollapseAtlas`. Start listening before the recording ends. If the writer pauses, keep the connection open to resume. **Disconnect** ends observation in Atlas. Use **Stop and save** in Unity to end the recording. After normal completion Atlas validates the final JSON and opens it. For a previous recording, use **Import JSON** and select the correct project first. Keep the original file if the import is interrupted.

For a compatible development player, launch a trusted build with `-atlas-performance 60`. In Atlas choose **Connect → Development player** and select `SyncollapseAtlas` beneath that player's `Application.persistentDataPath`. On Windows this is typically under `%USERPROFILE%\AppData\LocalLow\Company\Product`. A development session is separate from the slower, once-per-second Memory recorder. Ordinary release players omit the frame sampler. WebGL has no local file recorder.

### Read the timeline

Click to inspect a frame. Drag to select a range. The wheel zooms under the pointer and a right drag pans. **Fit selection** magnifies the measured range. **Full session**, a double-click or **0** resets it. Use **←/→** to step, **Shift+←/→** to select, **↑/↓** to zoom, **Page Up/Down** to pan and **Home/End** to visit the visible edges. Click a channel name to toggle it. At least one channel stays visible.

- Scrub the common cursor across the traces. The selected interval controls the statistics. Zooming alone changes the view. **Next peak** visits up to 256 of the longest frames over budget. Blank counters indicate unavailable measurements. Timing from Unity may arrive several frames late.
- Under **Targets**, set the target frame rate and the allowed percentage over budget. Leave optional CPU, GPU, memory, GC, draw call or triangle ceilings empty to disable them. **Counters** shows the coverage of each measurement. **Signals** shows supporting evidence, confidence and follow-up checks. Verify suspected bottlenecks on the target device under matched conditions.
- For two ranges, select the first and choose **Pin as A**. Select the second and choose **Compare to A**. For different recordings use **Compare → Add reference** for an individual session or the eight most recent alternatives. A positive frame-time delta means slower frames. Check the hardware, scene, display, quality, frame limits and gaps before drawing a conclusion.
- The mean FPS is the sample count divided by measured time. Percentiles rank durations. The 1% and 0.1% lows use the total time of the slowest frames in each group. Atlas withholds them before 500 and 5,000 samples respectively. A stutter exceeds twice both the median duration and the frame budget. Missing numbers remain unavailable.

**Review retention** lists local imports exceeding the saved count or space allowance. Review the IDs and sizes before confirming. The open session and the original JSON files are preserved. SQLite can reuse the space. Changing a limit alone removes no recordings.

## Trace asset use

Choose **Asset Intelligence → Analyze**. Start with the inspector for a scene, prefab or asset. Check the reason, GUID, incoming references and evidence. **Follow links** opens **Links**. Trace dependencies in either direction and distinguish a direct reference from a chain. Two or more reachable entry points make an asset shared. A cycle can be disconnected from every scene.

### Refine the analysis

- In **Rules**, enter roots such as `Assets/Story/*.json` and exclusions such as `Assets/DLC/*`. Separate multiple values with `|`. Patterns accept `*` and `?`. Exclusions remove candidates from consideration while keeping their links.
- Map a loader with `Voice.Find=Assets/VO/{key}.wav`. Register `packs/config.json` as an external key to resolve a known name. Atlas never opens a path through this field.
- Enter compilation symbols such as `UNITY_STANDALONE_WIN | USE_AUDIO`, the assembly platform such as `WindowsStandalone64` and 0–100 recent captures per type. Choose **Save and analyze**. Repeat for other targets before acting on conditional code.
- Import recordings from Performance or Memory and reports from Builds. Under **Sessions**, choose two scenes or runs. Compare which assets were recorded in each. A synthetic capture or a file changed since the capture gives historical evidence. A resident object can outlive the scene that created it. An unobserved asset can still be required.

### Review matches and model costs

Under **Matches**, **Exact only** compares file content with SHA-256. Two identical sources may have different GUIDs or importer settings. **Find matches** also looks for similar images, audio or model shapes. Open the pair and inspect both sources. Similarity can miss a crop or a time offset, and can group different materials or sounds. The search is bounded. Check skipped files and partial results before reporting. In **3D**, choose **Measure models** to rank source geometry by triangles, vertices, buffers or file size. Buffer sizes are estimates. Review references before optimizing a copy.

### Put assets in quarantine

A potentially unused asset is a lead for review. Inspect unresolved loads, alternate builds, remote content, plugins and custom loaders first. Back up your project independently. Stop Play Mode and close Unity or coordinate with the companion.

1. Select eligible candidates in the inspector. **Review** accepts up to 100 pairs. The first approval authorizes rechecking and backup. Atlas rereads dependencies and the working tree, verifies each asset and its `.meta` and lists related files it will keep.
2. With Unity open, choose **Tools → SYNCOLLAPSE Atlas → Optimization → Coordinate asset quarantine…** and match the code within two minutes. Follow the prompt for a fresh code if needed.
3. Review paths, unknown loads and risk. The final confirmation removes the listed pairs from the project. The local vault keeps their bytes. Test all supported targets. Do not discard the vault or move the project before verification.
4. In **History**, choose the action and restore a pair or all pairs. Atlas checks original paths, signatures and GUIDs. A conflicting destination blocks recovery. Preserve both versions and resolve the conflict first. Check the project again after Unity finishes importing.

## Compare project versions

1. Choose A as the earlier version and B as the later one. Each side can be the active folder, a second Unity project directory, a local Git revision, a verified backup or a metadata snapshot. Select two directories even if neither uses Git. For Git, review repository trust first. Select branches or enter a commit. Atlas reads committed blobs without changing the checked-out branch.
2. Under **Options**, decide whether to include generated files and caches. For a release audit keep **Read all files and recompute hashes** enabled. For a faster repeat scan, cached hashes can miss edits that preserve path, length and time. Apply settings before **Compare**. Close tools that keep changing the source.
3. In **Changes**, sort or filter the list. Positive growth means more bytes in B. The same GUID can connect a moved file even after edits. Duplicate GUIDs and inferred moves need review. Open **Impact** for scope, warnings, version changes and affected paths. A Git LFS pointer represents only the pointer stored in Git.
4. Choose **Inspect file**. Switch between a split and a unified text view. **F7** and **Shift+F7** move between changes. Search and use **F3** to advance. Ignoring spaces can obscure meaningful indentation. **Unity & settings** shows recognized object and property edits. Check the source lines for partial parses. Unsupported binary formats have no invented property list.
5. For images and matching video times, use **Wipe**, **Overlay** or **Pixel difference** at equal resolutions. Check the scaled preview warning. Audio shows A above B on a shared time scale. For supported models, compare both views and the geometry figures. Missing external buffers, large files or snapshots can prevent a preview.
6. In **Evidence**, choose captures from the correct builds, devices and scenes for each side. Select **Compare evidence**. Review differences in download, build duration, memory estimates or measurements and frame statistics. Metadata alone cannot prove which revision a session recorded. Rerun the same scenario before attributing a regression to an edit.

### Save a baseline

**New snapshot** records the active project's metadata. You can link a backup and the selected evidence for B when appropriate. Use **Snapshots → Use as A** for a later comparison. A snapshot has no source bytes. For code review or restoration, keep a verified backup or an appropriate Git revision as well. Snapshot retention defaults to 32 snapshots and 512 MiB per project. At either limit, creation stops until you adjust the limits or explicitly remove an older snapshot. Removing a snapshot leaves its backup intact.

## Run local rules

Open **Automation**. Rules and templates start disabled. For practice, choose **Signal Harbor rules** in a demo copy. For a real project, start with one notification and one sample file.

1. Under **Limits**, choose a separate output folder outside every project for backups, converted copies and masked reports. Imported rules cannot specify a folder. Make sure the drive is available and has space.
2. Choose **New rule** or duplicate an existing rule. For example, trigger on a new file. Require a texture and a longest side over 4,096 pixels. Mark the file for review. **Validate** checks the structure. Use groups to combine all or any conditions, and negate a condition if needed.
3. Use **Dry run** with representative files or project facts. Review matches, missing data, proposed steps, permissions and conflicts with other rules. A missing value is unknown. It cannot satisfy a negated test or activate the alternative by itself. Some facts only exist when a real event arrives.
4. **Save rule**, review its scope, permissions and steps, then **Enable rule**. A registration rule can apply to newly registered projects. A manual rule needs **Run now**. Higher priorities run first. **Pause rules** stops automatic processing for this project. Cancel an active operation with **Esc**.
5. In **History**, use **Inspect execution** to check conditions, attempts, time, errors and outputs. **Review** lists flagged files and optimization requests. Marking an item reviewed only updates the local record. After interruption check already completed steps before retrying.

### Schedule a daily backup

Start with the daily backup template. Choose a zone and time, select the Unity-closed condition because automatic backup requires a closed editor, and decide whether to skip a missed time or run once. Choose a realistic timeout. Check **Next run** after enabling, then **Last run** and the verified backup in Backups after execution. Restore to a separate directory to test your recovery plan.

Leave Atlas open. It observes enabled projects even when another project is selected. A closed app has no running scheduler or watcher. Calendar catch-up cannot reconstruct missed file events. Startup means starting Atlas. Idle and AC power depend on the operating system. Large bursts, sleep, file locks and full queues can cause missing or delayed observations. Rescan and verify manually after an overflow.

### Connect Unity events

Atlas detects file changes in Assets and can watch Packages and ProjectSettings. These events describe the filesystem. To report actual imports in Unity, enable **Tools → SYNCOLLAPSE Atlas → Automation → Report asset imports**. For builds, use companion reports or import a supported report into Atlas. Import a real recording to test frame budgets and comparable regressions. A project selection in Atlas and a detected Unity close are separate events. A missing lock, unsupported build or absent recording can prevent a trigger.

Rules use only built-in steps. A conversion writes a copy. A request for optimization creates review work. A before-optimization rule is limited to a snapshot, local record or notification and depends on a separately approved operation. Inspect exports before sharing them. Names, thresholds, conditions and notes may be private.

## Inspect and reduce a 3D model

Open **AssetOptimizer → 3D models** or press **Ctrl+Shift+8**. No project is required. Keep the model with its original material, buffer and texture files. In Signal Harbor, open `Assets/Harbor/Markers/Breakwater.obj` and try **Mobile**.

### Inspect the source

Click a part. Orbit with left drag, pan with Shift and drag or the middle button, zoom with the wheel. Press **F** to frame the selection, **Home** to reset, **1**, **3** or **7** for front, right or top. In viewport options set projection, grid, axes, background, studio light, UV channel or texture visibility. The preview approximates materials under studio lighting. Check the actual shader and lighting in Unity.

Use **Inspect** to review channels, dimensions, materials, referenced files and diagnostics. Choose a finding to locate available examples. Try wireframe, normals, UVs, vertex colors, material IDs or backfaces. An inspection-only message protects unsupported channels, rigs, animation or other structures. Keep the original for authoring. A preview of static geometry cannot reproduce a full scene.

### Reduce and compare

1. In **Reduce**, choose a preset. Set the percentage to remove, or enter a positive triangle target to override the slider. Set the relative error tolerance. Lower tolerances keep more detail. Preserve borders, creases, seams, normals, materials and attributes where needed. A target can be unattainable.
2. Select a part to lock or pick a surface point and protect a radius. Masks stay with this model. Try **Preview**. Check the resulting triangle count, vertex count, estimated buffer bytes and protected regions. Compression and quantization are output settings. Check final file size after export.
3. Compare synchronized panels, wireframes, silhouettes and overlay. Press **Space** over the viewer to switch A/B. Run **Measure surface distance** for the sampled deviation view. Inspect small features, texture seams and edges at the intended camera distance. A smaller model does not predict an FPS gain.
4. Choose **Export copy** and a folder outside Unity. Review the paths and format. Atlas reopens outputs before publishing. Keep all files in the resulting folder together. **3D history → Compare in Project Diff** verifies the original and the selected output level before opening them. If the source changed, run the job again from a fresh inspection.

### Generate levels of detail

In **LODs** keep 2–8 levels. Set **Keep %** to 100 for the first, then use strictly decreasing percentages such as 65, 35 and 15. These are percentages retained from the source. Set descending **Screen %** thresholds, for example 60, 30, 15 and 2. Below the last threshold the preview can cull the model. Increase the reference distances for inspection. Try each level, then **Follow camera**. Tune error and screen thresholds until the transitions are acceptable.

For Unity, enable **Add Unity LODGroup** before export. In a trusted test copy install the Atlas companion first. Manually copy the verified `Model.atlaslod` into a new location in Assets. Inspect the imported LODGroup and its renderers. The file carries static levels and approximate base materials. The individual model files are separate alternatives. The custom importer must stay available while the project depends on that format. Review material assignments, shader variants, LOD bias and culling in the target build.

### Process a batch

Drop multiple models or a folder. In **3D queue**, apply a preset to selected jobs, choose whether to keep folders and set priorities. Review every source and destination. Queue entries can be cancelled or retried. In **3D history**, check interrupted or failed jobs and verify output before retrying. Export a report for the selected workflow. History retention concerns the local record. Keep any generated files you need.
