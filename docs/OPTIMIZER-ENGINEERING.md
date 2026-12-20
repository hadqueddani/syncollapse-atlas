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

