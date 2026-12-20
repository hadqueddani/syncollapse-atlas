# AssetOptimizer engineering record

## 20 December 2026 · Baseline

The SHA-256 Git checkout of Atlas started at 7bdacd1. Locked restore, the nine-project Release build and the full 99-test suite passed with local media and editor fixtures. No customer projects are used as test fixtures. The next distribution is 1.1.0 RC 1. Work stays in this checkout until publication is requested.

## Integration contract

- A dedicated Atlas.Optimizer assembly owns discovery, probing, verification, encoding, jobs, recovery, comparisons and reports. The desktop composition root shares Atlas projects, localization, settings, themes and command routing.
- Store media metadata, work and history in a separate SQLite WAL database under the same LocalState. A long file scan in the main catalog cannot block media journal writes. Expose presets as versioned data, never as executable command lines.
- Use the existing SkiaSharp and WinMM dependencies. Build FFmpeg and FFprobe together from pinned sources for Windows x64. Locate them relative to the application, independent of PATH. Exercise encoders with actual frames at runtime. Never distribute the workstation’s existing tools, drivers or user content. Document codec availability and commercial limitations.
- Default to new files. Bind approval for replacements to the input identity, sidecar and settings. Reopen output before publication. Same-directory staging enables atomic replacement. Keep verified recovery copies in local data even if final publication fails. Treat unexpected application exit as an interrupted job, with explicit review on restart.
- Exercise synthetic stills, video and audio, codec discovery, damaged inputs, lock contention, cancellation, deliberate interruptions, disk budgets, project scopes and rendered desktop views. Follow with a measured mixed-media workload, offline documentation and the installer and portable validation gates.

## 20 December · Engine and formats

Built the offline FFmpeg 8.1.4 pair with the file and pipe protocols, shared LGPL libraries and a restricted set of input demuxers. The eight initial tests passed against this build. They covered 8 image formats, 7 audio formats and 5 containers using 7 CPU video codecs, plus available NVENC hardware and an alpha-channel round trip. The initial ADTS fixture exposed a duration estimate of 1.29 s for 1.97 s of decoded AAC. The probe now measures the decoded timeline for raw AAC. AVIF exports with unapproved transparency loss, ambiguous layers, HDR and unverified high precision conversions are refused.


## 20 December · Safety and observability

The queue preflights each destination and reserves estimated space per volume. A single-use plan binds paths, hashes, settings and the batch identifier. A per-profile file lease serializes writers. New files use no-overwrite moves. Replacements require a separate consent token, a matching type, a verified copy under OptimizerRecovery and a stable source/sidecar, then use File.Replace. Recovery records interruptions without replaying writes. Recovered originals go into a separate destination and never overwrite another file. Pending jobs stay in SQLite when the batch stops.

CSV and JSON export per-file outcomes and signed payload differences. Only verified completions count toward totals. CSV protects text cells against formula interpretation. JSON presets reject unrecognized properties. The monitor accounts for completed child process CPU ticks and uses Windows PDH for the busiest measured GPU engine for Atlas process IDs. Missing counters return null.

Same-format PNG, JPEG and WebP encodes can retain ancillary tags and color information with an 8 MiB metadata cap. Recompression tests check metadata retention/removal and PNG color chunks. Tests covered late collisions, a locked file, changed sidecars, a constrained free-space provider, a restart before and after publication, and termination of an active AV1 process.


## 20 December · Desktop integration

The Atlas rail switches between the original tools and a second nine-section workspace. The same project, themes, shortcuts and operation lifetime are shared. Pending files use a virtualized list. Mixed selections are explicit and only the current filtered scope runs. The editor binds typed fields, with a separate output policy. A/B comparison reads a bounded preview or streams audio and video. The history view is paged in groups of 250. Per-pixel and single-sample PSNR are labeled separately.

Rendered tests found two problems that pure view-model tests missed. Resetting combo box item sources could leave a blank selection. Changing the format could revert the previous value. Bindings now track indices and refresh only affected option lists. Notices have their own row. Closing during a search no longer touches a disposed cancellation source. A 250-image headless UI batch checked virtualization and dispatcher activity. Playback tests decoded both PCM streams to a test sink and presented both video streams.

The initial suite passed 121/121. `validation/optimizer-600.json` records the 600-file mixed batch, including hardware, test corpus, cold and repeated scans, sampled resources and timings. These are local measurements with synthetic inputs. Audio and video are short and repeated. GPU counters were unavailable during this CPU-only run.


## 20 December · Self-contained Windows tools

The Windows build distributes a fixed FFmpeg 8.1.4 and FFprobe pair with seven replaceable shared libraries. The upstream FFmpeg release signature was checked against fingerprint `FCF986EA15E6E293A5644F10B4322F04D67658D8`. Builds use the sources and flags under `tools/MediaKit`. Only file and pipe protocols are compiled. The shipped engine supports OpenH264, Kvazaar, libvpx, libaom, LAME, Vorbis, Opus and WebP, alongside native FFmpeg codecs. NVENC is optional. SkiaSharp handles common stills. Engine detection checks executable output and actually encodes short test samples. An unavailable user override falls back to the included engine with a notice. If both are unavailable the native still path remains available.

Git is a separate CLI process with repository trust and operation confirmation. A compact Git 2.56.1.windows.2 build is included for computers without a full installation. Its local transport patch is in `tools/GitKit/file-transport.patch`. HTTPS uses curl 8.24.0 with Windows Schannel. The curl release signing key fingerprint checked was `27EDEAF22F3ABCEB50DB9A125CC908FDB71E12C2`. Use full Git for LFS, signing, shell hooks, credential helpers and configured SSH environments. A per-commit identity can be supplied when Git has none. A file with the LFS attribute cannot be added through Atlas without an available filter.

Both source tarballs were extracted and rebuilt offline using the included recipes in clean Linux build directories. All rebuilt executables and DLLs were copied into a separate Windows test publication. It passed the same local `--verify-installation` conversion, digest and reporting checks. The resulting binaries differ from the pinned artifacts. The check proves a working source rebuild, not byte-identical reproducibility. Released binaries and corresponding inputs have separate SHA-256 manifests.

The application runs without configuring PATH or installing a .NET runtime, Unity, Git or a media pack. The installation self-test uses its own temporary state. The PowerShell distribution test checks selected loaded modules, target package files and two real launches for each isolated deployment.

## 20 December · Failure handling and quality checks

- MediaStore initializes on a worker. Corrupt or unrecognized SQLite journals with SQLite error 11 or 26 are preserved under a separate generated directory. Future schema numbers fail closed. Damaged JSON rows are skipped with a notice. The optimizer recovery payload and project catalog remain separate.
- New outputs reserve an exclusive name. The journal records Windows volume, file identifier and creation time. Only the matching temporary may be removed during cleanup. The internal write flag for the external encoder is enabled only against that still-open reservation. The ordinary command builder refuses an existing file. An overlapping read handle denies writers during replacement.
- PCM, FLAC or ALAC to compatible WAV/FLAC with original rate and channels and no normalization verify every decoded sample via SHA-256 of canonical signed 32-bit PCM or 64-bit float PCM. Tests include 16, 24 and 32-bit integers and 32 and 64-bit floats. Other conversions undergo a full decode or native still decode and geometry, timing, stream and format checks.
- GIF uses a bounded block scan for frame delays and repeat settings. Palette generation is per frame. Timing and loop counts must match for animated outputs. A 12-frame fixture includes a final pause and a finite loop count. Alpha-bearing stills require explicit loss permission for conversion to GIF. High-bit-depth video alpha is protected.
- The inspector separates recorded parameters from current editing state. Search from Overview opens matching queue rows. The history report scope is the visible selection or page.
