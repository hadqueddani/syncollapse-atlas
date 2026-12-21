# AssetOptimizer

Use **Ctrl+Shift+O** to switch between the project workspace and AssetOptimizer. The two workspaces share your projects, language and theme. Media files can come from any trusted local folder. A Unity project is optional.

For 3D work choose **3D models** or press **Ctrl+Shift+8**. The Engineering tools chapter covers supported geometry, LODs, model comparison and exporting new copies. Media recipes and the 3D queue are separate.

## Your first batch

1. Open **Overview**. The inspector shows the processing engine, tested encoders and available formats. Leave the custom FFmpeg path empty to use the bundled engine. If a portable installation loses access to a custom pair, the workspace reports the fallback to its included engine.
2. Drop files or folders onto the media workspace, press **Ctrl+O** or choose **Add folder**. To inspect the active project, select **Analyze project**. This scans its Assets folder. Review **Import issues** for unreadable, unsupported or blocked files.
3. Open **Images**, **Audio**, **Video** or **Queue**. Type part of a path, name or preset into the search box. Press Enter from Overview to see matches in Queue. Filter by suffix, minimum MiB, status, recommendations, duplicates or checked items. The queue can contain files from multiple projects.
4. Select one pending file. Pick a preset and edit its parameters in the inspector. Changes apply to the selected file. Choose **Apply to checked** or **Apply to visible type** to copy those settings to other visible pending files of the same type. **Run first** raises priority for the next run.
5. Start with **External folder** and choose a separate writable location outside Unity projects. Check only the items you want. If no visible row is checked, the batch includes all pending rows in the current view. Confirm the count on **Review & run** and read the exact paths and warnings. Cancel the preview to make changes.
6. Choose **Start batch**. Pause stops scheduling after active files. Resume continues the same run. **Stop file** cancels the selected active job. The global cancellation control stops the batch. Verified outputs stay on disk, and jobs that never started remain pending. Inspect failures and select **Queue again** to rescan the current source into a new job.
7. Select a result and choose **Compare**. Review it at its intended use size and listen to synchronization cues. Export CSV or JSON before clearing the session. **Clear finished** only clears the working list. History remains in the local catalog.

## Choose an output policy

| Mode | Effect |
| --- | --- |
| External folder | Default. Exports to a separate folder, with numeric suffixes for collisions. |
| Copy beside each source | Creates a new file with an Atlas suffix. In Assets, Unity may assign it a new GUID on the next import. Existing links continue to point to the original. |
| Replace with backup | Requires compatible same-format content and two reviews for this batch. Each file needs an independently verified recovery copy before replacement. Atlas resets the mode after the batch. |

Close Unity and other writers before working next to sources or replacing files. Atlas checks the original, import sidecar and output path again before publishing. It never rewrites .meta files or redirects references. A missing or invalid GUID blocks replacement inside a recognized project. Generated folders, Packages and ProjectSettings cannot be replacement destinations. An unrelated file, a late output collision, a locked source, an active editor or insufficient room can block a job. Use an external copy when the filesystem cannot provide the required guarantees.

The media queue uses `optimizer.sqlite3` in the active data folder. **Recover original copy** verifies the file under `OptimizerRecovery` and writes a new copy to another folder. Keep the entire data folder, including backups, when moving a portable installation. An interrupted job is recorded for review, even if its output was already published. Check the destination, sidecar and recovery copy before retrying. Atlas never replays a replacement at startup. A damaged SQLite journal may be preserved under `OptimizerDamaged-*` before a fresh one is opened. A newer database version requires a compatible Atlas release.

## Image settings

- Output choices include PNG, JPEG, WebP, AVIF, BMP, TIFF, TGA and GIF. Quality affects lossy encoders. PNG compression and FLAC compression trade encoding work for size. WebP offers a lossless setting. A longest edge of 0 keeps the dimensions. A positive value shrinks oversized images while maintaining the aspect ratio. Resizing changes pixels even with lossless encoding.
- For UI artwork, check the alpha channel and color profile. The native path handles compatible PNG, JPEG and WebP files. Same-format recompression can preserve supported color and ancillary chunks up to 8 MiB. Removing metadata can affect provenance. Cross-format tags may be lost. Check the output profile and colors.
- **Allow transparency loss** is required when the target cannot carry the source alpha. GIF has binary transparency. Animated GIF export checks frame count, the delay sequence and the loop setting. Other animated images may be inspection-only. High precision, HDR, rotated images, layered inputs and unusual color profiles can block conversions.
- Names and available Unity importer fields help identify masks, normal maps and linear data. Misclassification is possible. These textures are limited to compatible native PNG at original size with profile, data and supported metadata intact. Atlas checks the decoded pixels. Treat the importer and runtime result as authoritative.

## Audio settings and timing

WAV, FLAC, Ogg Vorbis, MP3, AAC in M4A or ADTS and Opus are available with the included engine. Keep original channels and sample rate for synchronized material. Opus uses 48 kHz. Optional normalization targets −16 LUFS in one pass. Lossy encoders, resampling and normalization can change transients or timing. Use a compatible WAV or FLAC for beat maps and loops. With unchanged layout and rate, supported lossless PCM transfers compare a hash over the decoded samples. Reducing bitrate cannot recover lost detail.

The waveform estimates levels using an 8 kHz stereo analysis stream. A silence interval requires at least 350 ms below approximately −50 dBFS in 10 ms windows. The detector reports gaps without cutting them. This approximation can miss high-frequency detail. Compare the original and result before replacing anything.

## Video settings and comparison

Choose MP4, WebM, MOV, MKV or AVI and a compatible encoder. H.264, H.265, VP8, VP9 and AV1 have software paths. QTRLE and FFV1 support specialized workflows. For transparency try VP9 WebM or QTRLE MOV, then confirm support in the destination player. A constant quality value is encoder-specific. Lower values favor fidelity. Bitrate targets and approximate output size use one pass. Duration, overhead, content complexity and audio affect the result. Leave FPS at zero to retain source timing. Odd frame dimensions may be rounded for chroma subsampling.

**Auto** uses a tested hardware encoder when available and can retry on CPU. The included build checks NVIDIA NVENC. CPU mode works without a compatible GPU. An explicit GPU choice does not silently switch processors. Audio can be copied when container-compatible, re-encoded or removed. Artwork, extra audio and other streams require an explicit discard choice where supported. Verify dialogue sync, aspect ratio and color in the target engine.

Drag the image divider or adjust the comparison control. For sound and video, choose the original or result and use the timeline for A/B playback. Playback uses scaled frames and stereo audio. A compatible Windows output device is needed to hear audio. PSNR identifies its comparison scope. Full image comparisons use decoded BGRA pixels. A video sample is taken near the middle and may be scaled. A matching sample does not prove every frame matches.

## Presets, reports and performance

Built-in profiles cover textures, UI, web images, music, sound effects, speech, ambience, recordings, cinematics, maximum compression and lossless workflows. Start from **Custom** to design your own. Choose **Save preset** to name a copy. On **Presets**, import or export schema 1 JSON. Recipes have typed fields and never carry a destination, executable, shell switches or permission to replace files.

CSV and JSON use checked rows in the current view, or all visible rows if none are checked. History is paged in groups of 250. A batch of hundreds can be exported directly from Queue. Reports can contain local paths, importer settings and hashes. Check them before sharing. Cumulative reduction equals original bytes minus verified output bytes. A negative value means the result grew. Copies and recovery data consume additional space.

Overview lets you limit simultaneous jobs (1–6), requested threads per job (1–8), decoding pixels and disk reserve. Start with one worker on low-memory machines. A codec may allocate extra helper threads. CPU and memory cover the Atlas process and tracked tools. GPU is a sampled Windows engine counter. A dash means no usable measurement. Recommendations come from observed sizes, resolutions, bitrates, audio formats and matching hashes. They never authorize cleanup. Reimporting an unchanged file can reuse cached data. Atlas rechecks content hashes during processing.
