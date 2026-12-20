# SYNCOLLAPSE Atlas Companion

Optional, editor-only local exporter. In Unity Package Manager choose **Install package from disk** and select this directory's package.json. Run **Tools → SYNCOLLAPSE Atlas → Export asset snapshot** after imports finish. Cancel from the Unity progress window. In Atlas use **Dependencies → Import snapshot**. A successful export replaces only its own snapshot under Library/SyncollapseAtlas. Canceled exports preserve the previous snapshot.

No player component, background watcher, socket, account, telemetry or remote endpoint is included. Results reflect the editor at export time. Dynamic references and later edits can be missing. Refresh the snapshot after changes. Use only with trusted local projects. SYNCOLLAPSE is independent of Unity Technologies.
