# SYNCOLLAPSE Atlas · Quality report

**1.1.0 RC 1 · Windows x64 · 20 December 2026**

For the 1.2 project engineering candidate see the [new QA record](../docs/ENGINEERING-QA.md). This page retains the 1.1 measurements.

Evidence uses Windows 11 Pro build 26200, .NET SDK 10.0.405, runtime 10.0.16 and 12 logical processors. All work involving file changes used the Atlas checkout, generated fixtures, demo copies or isolated test installations. No production Unity project's assets were converted. The [1.0 report](QA-1.0.md) and [previous package record](distribution-1.0.json) remain available.

## Distribution verification

The [Windows release evidence](distribution-1.1.json) identifies source `25c7f15266ae5cf7ac756592e43bdf62b57e5c09b67da88954bed8b3e6210aff`. The clean Release build produced zero warnings and errors. **134 tests passed, zero failed and zero skipped** with the included media tools and a real Unity snapshot. NuGet reported no known vulnerable packages in its direct and transitive query at build time. The release checked 24 NuGet runtime packages, 16 MediaKit and GitKit files and the native import tables. The private-path check found zero matches across 375 published files and both containers. All nine first-party assemblies passed the debug metadata check.

| Windows x64 | Bytes | SHA-256 |
| --- | ---: | --- |
| Per-user MSI | 129,314,816 | `4ed669aa94e1b6399c2d92b63a4d5712b7f6bfd77b97a1ebf4df7903dad5f26d` |
| Portable ZIP | 131,936,457 | `2f586f7c7d1cfe9b077c5ddaf967ac8c43cccf7051c645043f5a86581f2d4ac3` |

Two Windows Installer wizard passes exercised cancellation, installation, Start menu registration, repair, hash verification and removal. The first used the default location and left the real catalog alone. The second used a fresh isolated target on the profile drive. The test catalog survived removal. Both passes verified every installed file again after repair. Repair and removal each logged the Windows Installer rollback folder diagnostic 2911, with the folder already absent, return code zero and no restart. The default target and test shortcut were absent after testing.

The installed build launched twice in the isolated location. Window readiness took 1,651 and 1,728 ms. The portable build from an independent extraction took 1,924 and 1,733 ms. All four instances responded, created or reopened SQLite, loaded their own .NET runtime, Skia, HarfBuzz and SQLite and closed normally. Both copies passed the restricted-environment conversion check. Separately, SHA-256 for each of the 376 ZIP entries, including `portable.flag`, matched the delivered ready-to-run folder. This folder had no Data directory at delivery.

## Clean operating system

The [guest result](clean-windows.json) used the same delivery hashes in a fresh Windows 11 Sandbox build 26100 configured with 3,072 MiB. Networking, virtual GPU, clipboard, audio/video input and printer redirection were disabled. The only shared inputs were the MSI, portable ZIP and test script. The only writable share was a fresh evidence folder. The test found no FFmpeg, FFprobe, Git, Unity or dotnet command and no global dotnet executable in Program Files.

Both packages opened real windows, responded to a Win32 message, created SQLite databases, loaded the five required private modules and closed normally. Each ran FFmpeg 8.1.4 with software encoders, verified WebP, FLAC and OpenH264 results and generated a report. The included Git created a repository, made a commit, pushed to a local bare repository inside the guest and read back the same revision. Installation and removal completed. The guest was discarded afterwards.

The [test harness](../scripts/Test-CleanWindows.ps1) uses the system account on a noninteractive desktop, complementing the ordinary-user wizard tests above. In early attempts the Windows system temporary directory was correctly excluded from media scanning. The harness now gives just its own guest processes a private, access-controlled temporary directory. It inspects windows by thread because that desktop did not expose a main window through PowerShell's process property. The application files stayed unchanged.

## Unity reimport

Two new copies of the sample and companion from the distributed ZIP passed a [round trip with Unity 6000.3.8f1](unity-media.json). The [procedure](UNITY.md#assetoptimizer-and-reimport) compiles a test against the shipped libraries. It compares the editor's direct dependency data and 62 project files before and after conversion. The only changed file was the test texture. The independent backup restored to identical original bytes.

## Test scope

See the [acceptance matrix](../docs/ACCEPTANCE.md) and [engineering notes](../docs/OPTIMIZER-ENGINEERING.md). The [release script](../scripts/Release.ps1) uses a clean Git export, locked NuGet restore, a Release build and the integration suite. With the [Unity fixture](UNITY.md) supplied, every test must run and pass. The 1.1.0 RC 1 package evidence is in [distribution-1.1.json](distribution-1.1.json). Use the label and source commit in that file to identify a verified build.

| Area | Checks and limitations |
| --- | --- |
| A01–A06 | Windows installation, discovery and catalog, native and virtualized scans, interactive storage, asset inspection, diagnostics and recovery. The actual editor stays closed during ordinary project operations. |
| A07–A09 | Trusted Git checkouts and a local bare remote, staged changes, commits, fetch, pull, push, divergence and LFS checks. Full and incremental backup, restore, tampering, interrupted operations, dependencies from Unity YAML and an editor snapshot. Hosted authentication and dynamic references need independent testing. |
| A10–A12 | Native window probes, large project and backup runs below. Rendered dialogs, themes, both languages, commands, compact navigation, local manuals, privacy checks and package inventory. |
| M01 | `Test-Standalone.ps1` checks pinned tools, native DLL imports, permitted protocols and the LGPL banner. A restricted child environment has Windows directories on PATH, an unavailable .NET installation root and no inherited engine settings. The published app generates and verifies three conversions and exercises the bundled Git, SQLite and reporting. |
| M02–M03 | Controlled images, profile and alpha retention, precision and texture constraints, animated GIF timing and loop count, video alpha, multitrack selection, software conversion, optional GPU, hardware fallback and complete decoding. Lossless transfers also compare decoded integer and float PCM where applicable. A/B playback used a PCM test sink. Physical speakers and every driver combination remain untested. |
| M04 | Mixed batches exercise both scans, the real queue, post-operation file hashes, CSV row counts and JSON totals. A separate 250-image batch checks Avalonia row virtualization, updates and dispatcher responsiveness. |
| M05 | Unreadable, damaged and locked files, changed sidecars, late name collisions, insufficient-space simulation, paths, cancellation, child processes, foreign temporary files, recovery copies, interrupted publication, damaged SQLite records and future schemas. |
| M06 | [Rendered workspace](assetoptimizer.png), English and Spanish, light and dark modes, responsive layout, selections, presets, A/B views, parameters and history. The render comes from the application consuming actual local encoder results on this test host. |

## Media measurements

The test imports equal numbers of 384 × 216 RGBA PNG files, 1.7-second stereo WAV files and 0.75-second 320 × 256 FFV1/PCM videos with Unicode paths. Audio and video use repeated short clips under different names. Images vary by seed. Two workers request two threads per encoder. Outputs are PNG, FLAC and software H.264/AAC in MP4. Timings below use the engine without a GUI. The queue interval includes scheduling, journal writes, conversion, validation and publication. A separate pass then rehashes every original and output and checks both report formats.

| Evidence | Verified | First scan | Cached scan | Queue |
| --- | ---: | ---: | ---: | ---: |
| [Initial run](optimizer-600.json) | 600 | 8.180 s | 0.672 s | 63.705 s |
| [Before journal change](optimizer-baseline.json) | 1,500 | 20.671 s | 1.566 s | 183.948 s |
| [Shared batch connection](optimizer.json) | 1,500 | 20.486 s | 1.551 s | 138.676 s |
| [1,000 of each type](optimizer-3000.json) | 3,000 | 41.241 s | 3.089 s | 289.431 s |

The 3,000-file run verified 842,259,233 original bytes and 143,966,394 output bytes. Zero failed, canceled or pending jobs. The peak sampled process working set including tracked children was 151,261,184 bytes across 975 samples. Mean sampled CPU was 13.69% on this machine. The guest-environment check started partway through that run, so treat the execution time as a workload measurement.

The second successful 1,500-file run processed 421,111,088 original bytes and wrote 71,985,066 bytes. The difference of 349,126,022 bytes describes these particular contents. Both copies still occupy space. The 471 samples include the test process and tracked children, with 144,621,568 peak working-set bytes, 13.74% mean CPU and 21.90% peak CPU. Short processes and peaks may fall between observations. No GPU figure was available in this software run.

An earlier 1,500-file trial returned a failure with quiet test output. The log did not identify a job or cause. Subsequent runs record the operation stage, error code and TRX. Both 1,500-file repeats above passed. Reusing the journal connection removes repeated open and close operations while retaining individual commits. These observations do not establish the cause of the first failure.

The [GPU test](optimizer-gpu.json) produced and decoded a synthetic 1280 × 720, 30 fps, 3.2-second H.264 video through NVENC. Eight of eleven readings reported GPU activity, peaking at 19.43%. Active child count returned to zero. Separate tests remove hardware support and exercise a retry on CPU. GPU support varies by device and driver.

## Project measurements

| Evidence | Result |
| --- | --- |
| [Native window](native-110.json) | 120,048 files scanned from a 1420 × 900 Win32 window in 12.825 s and 0.965 s. The second pass reused 120,047 entries. All 295 message probes responded, with a maximum of 79.86 ms. The measurements cover message processing and do not measure frame rate. |
| [Large project](scale-110.json) | 240,005 files, including a sparse 24 GiB file. Initial scan 27.524 s, incremental scan 1.884 s with 240,004 entries reused. Duplicate search 48.659 s. The dispatcher continued to run. Logical size includes unwritten sparse regions. |
| [Backup](backup-110.json) | 1,107,296,470 written bytes. Full pack 11.122 s, incremental pack 2.473 s and 228,055 bytes, verification 0.843 s, complete restore 9.132 s. Independent SHA-256 comparison covered all 2,053 restored files. |

## Reproduction

Use the [build instructions](../README.md) on a disposable local Windows test account. Keep ample free space. The measurement scripts write fresh evidence under `artifacts/Measurements`. Local disk, caches and other work affect these numbers.

```powershell
.\scripts\Measure-Optimizer.ps1 -PerFamily 500
.\scripts\Benchmark-Native.ps1
.\scripts\Benchmark-Backup.ps1
.\scripts\Benchmark.ps1
```

For the complete package procedure see [Windows packaging](../packaging/README.md). `Check-Imports.ps1` reads regular and delayed native import tables and rejects unreviewed dependencies. A separate check with `avfilter-11.dll` intentionally omitted from a disposable test copy identified all three dependents. Static imports cannot cover dynamically loaded drivers. The isolated launch tests complement this check. The host itself has development tools installed.

## Limits before wider distribution

The target is Windows 10 22H2 and Windows 11 x64. Clean Windows 10, Windows N, other GPU and audio hardware, other security software and updates across older installed versions require independent tests. The candidate is unsigned. Complete signing and commercial review of applicable codec rights and third-party conditions for each intended territory. See [third-party notices](../THIRD-PARTY-NOTICES.md).
