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

## Project engineering acceptance matrix

See the [reproduction and QA report](ENGINEERING-QA.md) for measured results and coverage boundaries. Use new isolated folders for all writes.

| ID | Exercise | Evidence required |
| --- | --- | --- |
| E01 | Open a copied Unity project | Version and scan resolve with the Editor closed |
| E02 | Import good, incomplete and corrupt files | Valid history survives cancellation and validation failure |
| E03 | Select a build tile and category | Inspector matches a real contribution and identifies its scope |
| E04 | Compare a baseline and targets | Adds, removals, moves, changes and warnings are observable, with separate output and packed totals |
| E05 | Inspect scene consumers | Shared paths, direct and indirect edges, cycles and untraced usage are distinguished |
| E06 | Estimate known objects | Pixel block sizes, mesh strides, audio load and source attribution match reference calculations |
| E07 | Import sessions | Editor and development player are labeled, unknown counters remain unknown |
| E08 | Simulate selected changes | Recomputed GPU and RAM projections leave source bytes and sidecars unchanged |
| E09 | Analyze evidence | Rules use the current platform, settings, diagnostics, graph, Git and backup context |
| E10 | Review multiple selections | Exclusions and conflicts are honored and duplicate savings are suppressed |
| E11 | Inspect evidence | Priority, uncertainty, quality risks and reversal are visible |
| E12 | Approve a change on a lab copy | All affected originals are backed up and verified before application. Untrusted, stale and synthetic inputs cannot authorize writes |
| E13 | Restore one action and remaining files | Verify contents, GUIDs and direct references. Refuse independent changes to the destination |
| E14 | Rebuild and recapture | Distinguish observed results from projections. Warn on unrelated, incomparable and stale pairs |
| E15 | Export analyses | JSON, CSV and local HTML preserve technical information and obey the masking choice |

Cross-check EN and ES, keyboard navigation, both themes, resized windows, DPI, virtualized tables, cancellation, protected paths, fault injection, migration, isolated package installation and the large native benchmark.
