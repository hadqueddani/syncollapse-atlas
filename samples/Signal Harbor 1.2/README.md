# Signal Harbor

An original miniature coastal scene for SYNCOLLAPSE Atlas. Created with Unity 6000.3.8f1 and the built-in render pipeline. To inspect the project in Atlas, scan the folder containing Assets, Packages and ProjectSettings. Opening Unity is optional.

- In **Dependencies**, start at **Signal Harbor.unity** and follow **North Light.prefab**. Filter by Scripts to find **HarborBeacon.cs**. The lighthouse also references the sound clip and materials.
- In **Assets**, preview **Tide.png**, inspect its .meta and try **Signal pair.wav**. In **Diagnostics → Duplicates**, find the two identical images. They have different names, different GUIDs and intentional uses.
- In **Build Analyzer** choose **Load Signal Harbor reports**. Nine captures in **Atlas Reports** come from isolated Windows runs with Unity 6000.3.8f1. Compare **Station.build.json** with **Station-optimized.build.json**. Both use two scenes. The bundled source represents the editable starting point.
- In **Memory Analyzer**, compare the model for **Tidal chart.png** against a lower texture limit and BC3. **Transition.session.json** shows the change of scene in Play Mode. Separate development-player sessions let you inspect the two workloads. The Editor adds its own memory overhead.
- In **Smart Optimization**, analyze the local copy and review the texture, grid mesh and audio. For real importer changes first install the optional companion in your copy, export a fresh inventory, read the projected effects and verify a backup. No change is required for the walkthrough.
- Make a full backup outside this project. Restore it to a new folder to compare the two copies.
- In a separate editable copy in Unity, open **Assets/Harbor/Scenes/Signal Harbor.unity**. Play mode rotates the beacon. The double chime repeats after each complete turn.

© 2026 SYNCOLLAPSE. This example is provided for local evaluation, editing and testing with Atlas. Unity Editor is a separate product. No third-party music or art assets are required.
