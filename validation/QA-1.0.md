# SYNCOLLAPSE Atlas · Quality report

**Windows x64, 1.0.0 RC 1 · 20 December 2026**

Validated locally on Windows 11 Pro build 26200 with 12 logical processors available, SDK 10.0.405 and runtime 10.0.16. All file mutations involved isolated fixtures, the Atlas checkout, sample copies or fresh test installations. No production Unity repository or external Git remote was used for write tests.

The [Windows distribution report](distribution-1.0.json) identifies the release sources as `27f228c12f1386642c11697ba9d0728605108eaf`. The clean export built without warnings or errors. All **99 tests passed** with a real Unity snapshot and the external FFmpeg converter. Running the same test binaries without optional inputs passed 96 tests and skipped the two editor-data tests and the FFmpeg test. The published graph contained 24 reviewed runtime packages. The configured NuGet source reported no known vulnerable direct or transitive dependency during this build.

## Delivered packages

| Windows x64 | Bytes | SHA-256 |
| --- | ---: | --- |
| Per-user MSI | 49,250,304 | `5488861f35fd3d61699af1f0de4ab373e27dec60e9fcf3f21226a85cae61b7cd` |
| Portable ZIP | 51,369,621 | `7c2e629087080e95307fa2da1a6aba2c32ce9f8ad3ebf9ba68387534506eee0f` |

The [release procedure](../packaging/README.md) explains the two MSI environments. Both exercised Cancel, Install, Repair and Remove through the native wizard. Installation registered the user shortcut and all 320 files matched their hashes before and after repair. The isolated run also withheld a guide and confirmed its recovery. Removal preserved the separate test catalog. Each pass recorded two Windows Installer debug messages with code 2911 during repair and removal. Both operations returned success, the system rollback folder was absent and no restart was requested. No test installation or Start menu shortcut remained.

The two installed launches and two ZIP launches used the delivered native libraries. Time to a responding window ranged from 1.286 to 1.961 seconds. Working set at sampling ranged from 155.8 to 160.1 MiB. The four idle intervals lasted 2.007 to 2.017 seconds and registered between 0 and 15.62 ms of process CPU time. The short idle samples cannot predict long-term use or scan performance.

A check across the published files, MSI and ZIP found zero matches for known private build roots. The eight Atlas assemblies contained no CodeView links or embedded symbols. The app host and all eight assemblies carried the source revision above. All 321 ZIP entries matched the separate ready-to-run copy byte for byte, including `portable.flag`. The working data folder is created on first launch. The 48 Signal Harbor files and 11 companion files matched the inputs copied into the [external UPM lab](UNITY.md). Keep the private QA workspace, diagnostic logs and screenshots outside customer downloads.

## Acceptance evidence

| ID | Checks performed | Evidence and limitations |
| --- | --- | --- |
| A01 | Per-user installer, shortcut, cancel, repair, uninstall, portable startup, SQLite reopen and separate catalogs | A wizard pass uses the default target. Native startup tests isolate the data folder with a marker. Loaded DLL checks verify that .NET, Skia, HarfBuzz and SQLite come from the delivered directory. An SDK is present on this machine. |
| A02 | Discovery, registration, opt-out trees, incomplete roots, built-in and package evidence, active editor lock, exact executable selection, duplicates, archive and rename | ProjectTests, CatalogTests, JournalTests and Windows integration. Confirmed installed Unity metadata `6000.3.8f1_1c7db571dde0` and launch arguments. No external project was opened by Atlas. |
| A03 | Unicode tree, junction loop, denied directory, locked files, changed lengths, stale results, cancellation and transactional index publication | InfrastructureTests, ScanTests, IndexTests and FailureLabTests. Rebuild after changes that preserve both timestamp and length. |
| A04 | Three scans, summary changes, map area, folders, categories and opening real index results from charts | StorageWindowTests and TreemapTests. The historical series stores summaries. File lists reflect the last published index. |
| A05 | Folder expansion, list, grid, search, inspection, metadata, decoded images and WAV, bounded text, explicit export and source preservation | AssetWindowTests, PreviewTests and MediaTests. Tested a real optional FFmpeg on synthetic WAV and MKV inputs. A physical speaker and arbitrary codec combinations remain unverified. |
| A06 | Matching SHA-256, duplicate and missing sidecars, conflicting or unresolved references, malformed dependencies, generated-file review and quarantine | DiagnosticTests, RecoveryTests, DiagnosticWindowTests and DialogTests. Cancel and default focus kept files untouched. Approved relocation, conflict refusal, recovery and purge were tested separately. |
| A07 | Status, text differences, commits, stale index refusal, literal paths, per-file staging, ignored-file conflicts, origin change, fetch, pull, push and divergence | Git 2.46.2.windows.1 and Git LFS 3.5.1. Used local temporary checkouts and a bare remote. No external credentials, hosted LFS service or network availability presumed. |
| A08 | Full and incremental packs, inventory, individual and project restore, unrelated destination, tampering, absent base, abrupt exit and external recovery | BackupTests, BackupWindowTests, ArchiveFormatTests, FailureLabTests and [backup lab](backup-scale.json). Child process exited during verification. A new session recovered its sealed pack. |
| A09 | Bidirectional traversal, edge filters, pagination, parser limits, incomplete and stale snapshots, duplicate GUIDs and editor evidence | SerializationTests, GraphTests, GraphWindowTests and [real editor checks](UNITY.md). Runtime loads, Resources, Addressables and custom references can escape both methods. |
| A10 | Large index, duplicate search, concurrent reads, deferred settings, dispatcher ticks and actual Win32 message handling | [Large tree](scale.json) and [native window](native-window.json). Different processes and fixtures. Timings include local machine load and disk cache effects. |
| A11 | English and Spanish, both themes, navigation shortcuts, actual dialogs, 2,000 review rows, mouse and keyboard resizing, saved preferences and small windows | WindowTests, LayoutTests, DialogTests and LocalizationTests. Rendered the nine modules at 1280 × 740, 950 × 650 and 830 × 455. The compact confirmation kept both actions visible at an owner height of 440. |
| A12 | Original icon and scene, About, generated local help, privacy, notices, pinned dependencies and self-contained packages | [Third-party notices](../THIRD-PARTY-NOTICES.md), [release tools](../scripts/Release.ps1) and [first-run capture](first-use.png). The product is unsigned. |

## Reproduce the measurements

Use a disposable Windows developer workspace with a writable local NTFS temporary folder and several GiB of free space. Run the commands separately after the locked restore. The tests overwrite only their designated measurement reports. Load and cache state can change results.

```powershell
.\scripts\Benchmark.ps1
.\scripts\Benchmark-Native.ps1
.\scripts\Benchmark-Backup.ps1
```

### Large file index

The [240,005-file run](scale.json) used 80,000 text assets, sidecars, generated cache entries, four project markers and a **24 GiB sparse file**. This measures indexing of logical lengths, not reading or transferring 24 GiB. Peak process working set is a cumulative high-water mark for the test process. CPU time can exceed elapsed time with concurrent processing.

| Phase | Wall time | Peak working set | Observation |
| --- | ---: | ---: | --- |
| First index | 21.088 s | 207.8 MiB | 240,005 entries |
| Incremental | 1.624 s | 207.8 MiB | 240,004 reused after one edit |
| Checks | 0.242 s | 211.7 MiB | 801 findings on intentionally incomplete data |
| Duplicate search | 38.294 s | 222.4 MiB | One expected duplicate pair |

The paged search matched 20,000 rows in 145.2 ms. The UI test used a headless Avalonia dispatcher. Its 95th percentile tick gaps were 33.4 ms initially and 34.3 ms on rescan. These values measure dispatcher intervals, not input latency or frame rate.

### Native window

The Win32 test launches an isolated process with the production Win32, Skia and HarfBuzz backend on a separate Windows desktop. It copies Signal Harbor, generates 120,000 additional files and executes both scans through the desktop commands with Storage visible. A worker samples the application window with [WM_NULL](https://learn.microsoft.com/en-us/windows/win32/winmsg/wm-null) and [SendMessageTimeout](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-sendmessagetimeoutw). It then selects an asset and checks the intended duplicate pair. Test dialogs supply folder choices.

| Run | Rebuild | One-file rescan | Window probes | Maximum response |
| --- | ---: | ---: | ---: | ---: |
| 08:06 UTC | 10.835 s | 0.988 s | 250 | 13.01 ms |
| [08:18 UTC](native-window.json) | 9.881 s | 0.866 s | 228 | 6.19 ms |

Both runs indexed 120,048 files, reused 120,047 and saw zero timeouts. The later run measured a peak working set of 235,393,024 bytes through the second scan. A message response only shows that the window thread could process a message. It cannot certify physical display refresh, GPU behavior or every real workload.

### Recovery workload

The [backup run](backup-scale.json) wrote **1,107,296,470 real bytes** including an ordinary 1 GiB file and 2,048 additional 16 KiB binaries. One small binary changed while retaining length and modification time. The full pack took 5.118 s, the incremental pack took 2.353 s and occupied 228,055 bytes, and verification took 0.855 s. Complete restore took 10.608 s. The test independently compared SHA-256 for all 2,053 files. This pack format does not preserve NTFS alternate streams, ACLs, sparse allocation or hard-link identity.

## Remaining release checks

- The Windows 11 results do not establish Windows 10 22H2 compatibility. Additional OS images, DPI configurations, assistive technology, GPUs and audio devices remain to be tested. Linux and macOS have no release build.
- The Unity package declares a 2022.3 minimum. Real integration validation used 6000.3.8f1. Public hosted Git negotiation, credential prompts, server policies and remote LFS transfer are outside the local Git lab.
- The early forced MSI path on drive D triggered Windows Installer error 1926 for rollback files in that volume's system folder. Do not override the installer target. The default profile location and a portable ZIP on D were tested separately. The final checker records any Windows cleanup diagnostic 2911 only after confirming that its system rollback folder is absent. No Windows system ACL, login, power setting or reboot was changed.
- Before public sale, obtain publisher approval and code signing, verify deployment on the remaining target systems and review distribution terms. No commercial license, public upload, billing system or activation service was created.
