# Acceptance test matrix

Use only synthetic projects for writes. The demonstration project must be copied to a workspace before mutation. Record the OS, build, result and limits in validation/.

| ID | Exercise | Required observation |
| --- | --- | --- |
| A01 | Install, launch without a shared .NET runtime, close, launch again and uninstall | A working shell, retained preferences and no project writes |
| A02 | Import a folder and discover nested projects including a Unicode path | Correct Unity version and pipeline evidence, no traversal through links or automatic upgrade |
| A03 | Scan, rescan, change one file and cancel a scan | Accurate counts and sizes, reused metadata, previous complete snapshot preserved |
| A04 | Navigate storage, growth, category and large-file reports | Totals reconcile to the index, comparisons show deltas and a chart opens real files |
| A05 | Browse folders, search, filter, switch views and select assets | Readable metadata, GUID and supported previews with safe external actions |
| A06 | Insert duplicates, missing sidecars, duplicate GUIDs, malformed packages and references | Findings state evidence and uncertainty. Cleanup requires a plan and confirmation and permits recovery |
| A07 | Use a disposable Git worktree and bare remote | Branch, status, diff, history, LFS rules, add/commit, fetch, pull and push obey explicit commands |
| A08 | Create full and incremental backups, restore one file and a whole project, corrupt an object and interrupt a run | Byte-identical restores, existing targets protected, corruption rejected and incomplete runs identifiable |
| A09 | Navigate forward and backward dependencies with and without the companion | Evidence level is visible, graph links resolve correctly, unsupported dynamic references remain uncertain |
| A10 | Scan a large generated hierarchy while exercising the dispatcher | Bounded work, virtualized or paged lists, measurable responsiveness, progress and cancellation |
| A11 | Exercise English, Spanish, both themes, keyboard navigation, compact window and restart | Readable, functional controls and stored preferences |
| A12 | Verify packaging, icon, notices, local privacy, version and documentation | Installer and portable hashes, dependency inventory and honest limits |

## Media acceptance matrix

| ID | Exercise | Required evidence |
| --- | --- | --- |
| M01 | Start the published application with system directories only on PATH | Local .NET, SQLite, FFmpeg, FFprobe, Git and software conversion work in the extracted and installed packages |
| M02 | Discover real formats, convert images and inspect Unity metadata | Decode the results, preserve supported alpha and profiles, protect data textures, verify GIF timing and leave GUIDs alone |
| M03 | Convert audio and video and exercise playback | Verify rates, duration, channels, codecs, optional audio, lossless sample hashes and CPU paths. Test available hardware separately |
| M04 | Run a large mixed batch | Cold and incremental scans, bounded queue, resource samples, output count and hashes, JSON totals and CSV rows |
| M05 | Cancel, interrupt, lock, damage or change inputs and targets | Preserve original bytes, refuse unsafe writes, distinguish foreign files, recover verified backups and avoid automatic replay |
| M06 | Operate the desktop in both languages and themes | Review paths, edit profiles, import/export recipes, compare outputs, page history and keep the dispatcher responsive |

A successful test on Windows 11 alone does not verify Windows 10. A synthetic benchmark does not guarantee performance on every disk or project.
