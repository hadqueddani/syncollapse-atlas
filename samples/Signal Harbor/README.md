# Signal Harbor

An original miniature coastal scene for SYNCOLLAPSE Atlas. Created with Unity 6000.3.8f1 and the built-in render pipeline. To inspect the project in Atlas, scan the folder containing Assets, Packages and ProjectSettings. Opening Unity is optional.

- In **Dependencies**, start at **Signal Harbor.unity** and follow **North Light.prefab**. Filter by Scripts to find **HarborBeacon.cs**. The lighthouse also references the sound clip and materials.
- In **Assets**, preview **Tide.png**, inspect its .meta and try **Signal pair.wav**. In **Diagnostics → Duplicates**, find the two identical images. They have different names, different GUIDs and intentional uses.
- In **Build Analyzer** choose **Load Signal Harbor reports**. The nine original build, bundle, inventory and memory captures in **Atlas Reports** come from isolated Windows runs with Unity 6000.3.8f1. Compare **Station.build.json** with **Station-optimized.build.json**. Both use two scenes. These historical measurements predate Marker Run. The installed Signal Harbor 1.2 reference preserves the original two-scene workload.
- In **Memory Analyzer**, compare the model for **Tidal chart.png** against a lower texture limit and BC3. **Transition.session.json** shows the change of scene in Play Mode. Separate development-player sessions let you inspect the two workloads. The Editor adds its own memory overhead.
- In **Smart Optimization**, analyze the local copy and review the texture, grid mesh and audio. For real importer changes first install the optional companion in your copy, export a fresh inventory, read the projected effects and verify a backup. No change is required for the walkthrough.
- Make a full backup outside this project. Restore it to a new folder to compare the two copies.
- In a separate editable copy in Unity, open **Assets/Harbor/Scenes/Signal Harbor.unity**. Play mode rotates the beacon. The double chime repeats after each complete turn.

## Marker Run and the engineering tools

1. From the workspace switch to Tools. Open **Project Diff** in a new copy. Compare the installed Signal Harbor 1.2 folder in A with the editable project in B. Inspect the new chime volume in `HarborBeacon.cs` and the light intensity under `Signal Harbor.unity`. The new project also contains Marker Run and two additional performance recordings. The installed reference is for comparison. Work on copies only.
2. In **Performance** choose **Load Signal Harbor reports**. Both `MarkerRun` recordings came from Unity 6000.3.8f1 on Windows, using real Play Mode and development player sessions. The workload is scripted, with a 144 FPS target and a 960 × 540 offscreen camera render in batch mode. Two explicit inventory calls can introduce spikes. Inspect the asset events for Marker.prefab and Route0.json. Compare the transition into Signal Harbor with the older transition to Tidal Station. Device names and capacities were removed. Capture conditions differ and measurements do not predict performance on another device.
3. In **Asset Intelligence** analyze this project. Follow the link from MarkerRun.cs to Marker.prefab. The prefab uses Breakwater.obj up close and Nearshore.obj at a distance. Both models use Cobalt.mat and Waterline.png. The script selects a route at runtime. The unobserved Route1.json remains reachable. Retired route.json is intentionally outside Resources with no known loader. Review any candidates manually. Copied files with newer timestamps can make session observations historical.
4. In **AssetOptimizer → 3D Models** import both OBJ files from `Assets/Harbor/Markers`. Leave the adjacent MTLs and texture in place. Compare the 36,248 and 3,240 triangles. Try a LOD preset on Breakwater and choose a new external folder. The scene uses a standard Unity LODGroup. The optional Atlas LOD importer is only needed for new `.atlaslod` files.
5. In **Automation** use **Signal Harbor rules**, or import one language from `Atlas Rules`. All four examples are disabled. Dry-run the marker rule with both OBJ files. Only Breakwater exceeds 20,000 triangles. The other rules observe route changes, scan on Monday at 14:00 UTC with the editor closed and write storage and performance reports after a build. Reports need an external output and an available capture. Atlas must be running to monitor events.

## Reproduce the scene

In a writable copy open `Assets/Harbor/Scenes/Marker Run.unity` and enter Play Mode. The camera waits two seconds and then crosses six pairs of markers. After seven seconds the demo loads Signal Harbor asynchronously. Select Pilot before starting, choose Route 1 for fourteen pairs or clear Change Scene to stay in the channel. The scene does not require Atlas.

For optional recording use the companion on the writable copy. The laboratory driver subscribes to `SignalHarbor.MarkerRun.Loaded` and forwards the resolved path and object to `Syncollapse.Atlas.AtlasUsage.Loaded`. Without this lab subscriber or your own integration, ordinary captures may lack custom loader records. Utilities under `tools/UnityLab` in the source repository run only in separate instrumented labs.

© 2026 SYNCOLLAPSE. This example is provided for local evaluation, editing and testing with Atlas. Unity Editor is a separate product. No third-party music or art assets are required.
