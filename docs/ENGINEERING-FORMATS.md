# Atlas evidence formats and analysis methods

Covers the build, memory and optimization formats introduced in 1.2 and retained in Atlas 1.3.0-preview.1. The advanced formats chapter describes the newer recording, evidence, rule, snapshot and geometry contracts. The English and Spanish guides describe the workflows. Signal Harbor (`Extras/Signal Harbor/Atlas Reports` in the installation) contains real, importable examples. Paths to source files refer to the source tree. The test layout (`tests/Fixtures/Engineering/Synthetic-Addressables.json`) is synthetic.

## Capture envelope v1

A capture is a UTF-8 JSON array. Write one object per element, using the exact lower camel case keys. Use string enum names. Emit the header first, at least one data record, then a completion record. One small synthetic build follows.

```json
[
  {
    "schema":"atlas.build", "version":1, "kind":"header",
    "utc":639334301659626426, "platform":"Unknown", "origin":"Folder",
    "label":"Example", "synthetic":true, "outputBytes":4096
  },
  {"kind":"file","path":"Example_Data/level0","bytes":4096},
  {"kind":"complete","count":1,"issues":0}
]
```

- Required header keys are `schema`, `version`, `kind`, `utc`, `platform` and `origin`. Time is UTC in .NET ticks, each 100 ns since 0001-01-01. Preserve integers when using languages with a floating-point JSON default. Never convert ticks through a JavaScript Number.
- Common optional fields are `unity`, `project`, `buildId`, `label`, `configuration`, `options` and `synthetic`. Set `synthetic` to true for fixtures. It applies to the whole capture. A synthetic record under a real header is rejected. Absence of a flag cannot prove authenticity. Check the origin yourself.
- Optional build fields are `outputBytes`, `installedBytes`, `downloadBytes`, `durationMs`, `detailed` and `result`. Omit an unknown optional value. Zero means an actual zero. Payloads in bytes are nonnegative integers up to 9,007,199,254,740,991. Atlas displays binary MiB and GiB. Video bitrates use decimal Mb/s.
- `count` excludes the header and footer. `issues` counts skipped or incomplete observations. Missing rows, repeated properties, unknown record kinds, unsupported versions, invalid paths and truncated arrays fail before publication. Additional properties may be ignored. Coordinate schema changes with the reader.
- Use forward slashes and normalized relative paths. Project assets belong under `Assets/` or `Packages/`. No rooted paths, traversal, drive-qualified names or control characters. A Unity GUID has 32 hex digits. An unset GUID is represented by an empty string. A SHA-256 digest has 64 hex digits.
- Limits include 1 GiB for a file, 2 MiB per record, JSON depth 24 and 4,000,000 data rows. These are input ceilings. Available RAM still limits a fully expanded comparison. Use smaller captures if necessary.
- Importer (`src/Atlas.Engineering/Data/ReportImport.cs`) streams records inside a single SQLite transaction. Duplicates resolve to the previous capture for the same registered project. The digest covers normalized data rows in order, then the normalized header and issue count. It is a content key, without a publisher signature. Cancelled or failed imports roll back. Indexes, preferences, metadata cache, local source associations and the action journal live in `engineering.sqlite3`. The v2 migration preserves v1 data. A future version is refused without deleting it.
- A portable JSON capture keeps original identifiers and can be reimported. A masked analysis report is a separate format for sharing. Manual association never runs code or grants permission to edit a project.

## Build records

Schema `atlas.build`. Supported origins are `Unity`, `Folder`, `Bundles` and `Addressables`. See BuildPart (`src/Atlas.Engineering/Build/BuildTypes.cs`). Every data row has `kind` and `path`.

| Kind | Required additional keys | Meaning |
| --- | --- | --- |
| `file` | `bytes` | One physical output path. Optional `role` and `fingerprint`. |
| `asset` | `bytes` | One packed contribution. Supply `guid` where available. Use `container` and `id` to distinguish repeated parts within and between containers. |
| `step` | `durationMs` | A build step name in `path` and optional depth in `id`. Parent and child times may overlap. |
| `scene` | | A scene path ending in `.unity`. |
| `edge` | `target` | Direct project dependency from owner path to target path. |
| `usage` | `target` | Reported scene membership. This does not imply a direct edge. |
| `bundle` | `bytes` | One bundle. Optional `group`, `role`, `location` and `fingerprint`. |
| `member` | `container` | Asset path and its containing bundle. |
| `requires` | `target` | The bundle at `path` requires the target bundle. An unlisted target is external to this layout. |

Optional `sourceBytes` and `importedBytes` describe the file and its imported representation. `rawBytes` is the raw size of the same representation as the packed part. Compression is raw / packed only with positive, comparable values for every part. `variants` requires actual shader variant evidence. Atlas does not count source keywords as compiled variants.

### Unity export

The companion uses [BuildReport](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/Build.Reporting.BuildReport.html), [BuildSummary](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/Build.Reporting.BuildSummary.html), build steps, [output files](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/Build.Reporting.BuildReport.GetFiles.html) and [PackedAssetInfo](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/Build.Reporting.PackedAssetInfo.html). An opt-in [postprocessor](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/Build.IPostprocessBuildWithReport.html) leaves existing build settings unchanged. An explicit [BuildPlayer](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/BuildPipeline.BuildPlayer.html) operation can request [DetailedBuildReport](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/BuildOptions.DetailedBuildReport.html). Reusing incremental results can yield zero packed records even after a successful build. [CleanBuildCache](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/BuildOptions.CleanBuildCache.html) is a separate choice with an explicit cache warning.

The desktop Windows batch operation requires the matching Editor, companion, existing Windows target, enabled scenes and a new output directory. Building a trusted project executes its build callbacks. The ordinary analysis and JSON exchange need no running editor.

### Attribution and comparison

- A detailed view requires a successful Unity report with detail requested, physical files, packed contributions, a reported total and no capture issues. Otherwise the Unity view is partial. Folder observations only accept file records. A folder total is the sum observed at scan time. It cannot reconstruct original assets, build duration or project settings. An imported path never grants access to a local output directory.
- File bytes, packed contributions, observed output, installation and transfer are independent measurements. The denominator for category shares is the whole selected metric. Unattributed differences remain visible. The packed total can be above or below the physical output. Files and their contents must never be added together.
- Comparison (`src/Atlas.Engineering/Build/BuildComparison.cs`) matches stable keys before any unambiguous path fallback. Different known GUIDs at the same path remain distinct. A resource split across containers contributes each part once. Repeated original sizes are attributed once. Anonymous Engine entries are grouped by type to avoid changes caused by unstable part numbers. A move with a size or content change appears as modified. A missing fingerprint cannot establish that the bytes were identical. Percent change is `100 × (after − before) / before` for positive baselines only. Multiple targets use the same baseline.
- Scene traversal uses direct [AssetDatabase dependencies](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/AssetDatabase.GetDependencies.html) and any reported scene usage. A visited set eliminates repeated paths through cycles or diamonds. The direct graph can include editor dependencies. Scene-only membership without a chain remains untraced. An item used by multiple captured scenes is shared. Inclusive totals may overlap. Exclusive bytes count only attributable entries in one scene, including its own packed scene data where available. No result proves exclusive runtime use. Dynamic loading can escape the graph.
- Delivery is `Local`, `Remote` or `Unknown`. The group key includes delivery. Bundle shares cover all bundles in the capture. Remote bytes do not enter installed size. Repeated membership indicates overlap. Matching size and fingerprints are stronger evidence than a matching member list. Neither authorizes deletion.
- Existing AssetBundle manifests can be exported with known membership. An optional adapter reads a compatible [Addressables BuildLayout](https://docs.unity3d.com/Packages/com.unity.addressables@1.21/api/UnityEditor.AddressableAssets.Build.Layout.BuildLayout.html) through the already installed package. It requires compatible members and the supported `Open` signature. The desktop accepts the converted Atlas JSON. Coverage depends on the producer. A live Addressables package version still needs qualification.

## Inventory and models

Schema `atlas.inventory`, origin `AssetDatabase`. Each `resource` requires `path`, `guid`, `objectId`, `sourceBytes`, `modified` and `metaModified`. Both timestamps are UTC ticks. Use distinct local object IDs for subassets of a file. One source path contributes source, imported and packed sizes once. Objects contribute their own buffer estimates. Optional fields include `sourceHash`, `metaHash`, `use`, `importer`, `override`, `bundle`, `sourceWidth`, `sourceHeight`, `sourceAlpha`, `alphaUsed`, `actualFormat`, `importedBytes`, `nativeBytes` and `animationBytes`. Supply at most one shape object. For exact names and limits see ResourceSpec (`src/Atlas.Engineering/Memory/Estimates.cs`).

The inventory must match the platform profile and the indexed source. If a copy changes timestamps, both SHA-256 hashes must agree to reuse the original evidence. Stale entries degrade to local file and sidecar evidence where possible. A new Editor export is required for actionable import settings. The raw inventory, a sample of engine counters and a simulation have different scopes. Never add the native, CPU and GPU columns. Profiles for unified memory especially require separation.

### Textures and render targets

`texture` requires `width`, `height` and `format`. Options include `mipmaps`, `mipCount`, `readable`, `layers`, `cube`, `depth`, `maximum`, `rowAlignment` (power of two bytes), `streaming` and `firstResident` (zero-based). The calculator (`src/Atlas.Engineering/Memory/TextureCalculator.cs`) uses these layouts for [Unity texture formats](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/TextureFormat.html) and recognized [graphics formats](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/Experimental.Rendering.GraphicsFormat.html).

| Format | Block dimensions | Bytes per block | Minimum blocks on each axis |
| --- | --- | --- | --- |
| R8 / R16 / RG16 / RGB24 | 1 × 1 | 1 / 2 / 2 / 3 | 1 |
| RGBA32 / ARGB32 / RGBAHalf / RGBAFloat | 1 × 1 | 4 / 4 / 8 / 16 | 1 |
| BC1 / BC4 / ETC RGB / ETC2 RGB or punch-through alpha | 4 × 4 | 8 | 1 |
| BC3 / BC5 / BC6H / BC7 / ETC2 RGBA8 | 4 × 4 | 16 | 1 |
| Square ASTC | 4, 5, 6, 8, 10 or 12 per side | 16 | 1 |
| PVRTC RGB or RGBA, 2 bpp | 8 × 4 | 8 | 2 |
| PVRTC RGB or RGBA, 4 bpp | 4 × 4 | 8 | 2 |

1. A virtual size limit reduces the longest 2D edge, preserving aspect ratio by rounding. No axis shrinks below one. Unmodeled importer behavior such as resampling and target-specific overrides can change the result.
2. For each level and each axis, `blocks = max(minimum, ceil(pixels / blockDimension))`. Then `pitch = ceil(blocksX × blockBytes / rowAlignment) × rowAlignment`. Level bytes equal `pitch × blocksY × depth × layers × faces`. Faces are six for a cube. Layers and faces stay constant. Width, height and 3D depth halve with integer floor down to one.
3. Sum requested levels up to the physical chain length. Full payload remains distinct from the subset resident from `firstResident` onward. Without a known first level, streaming residency is unknown. The CPU model includes a copy of the pixel payload when readable. A missing copy means zero modeled copy bytes, leaving object overhead unmodeled.
4. GPU levels use [Texture.graphicsFormat](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/Texture-graphicsFormat.html) when reported. [RGB24](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/TextureFormat.RGB24.html) can expand to RGBA32. A hypothetical format conversion discards the old graphics format. An unrecognized format leaves the affected estimate open. RGBA32 without mips at 4096² and 2048² yields exactly 64 MiB and 16 MiB of pixel data respectively.
5. `render` supplies a `color` texture shape, `depthFormat`, `samples`, `resolve`, `temporary` and `camera` when known. Model a single sample as full color plus base depth/stencil. For MSAA use `(colorLevel0 + depthLevel0) × samples` plus the full color chain when a separate resolve surface exists. `None` color permits depth-only surfaces. Unspecified `Depth` is ambiguous. D24 counts three bytes, D24/S8 four, D32/S8 assumes eight including platform-dependent padding. Actual render target memory may differ due to alignment, aliasing, temporary reuse, tiling or driver behavior.

### Audio, geometry and video

See the audio and geometry models (`src/Atlas.Engineering/Memory/AudioAndGeometry.cs`).

- `audio` requires `frames` (samples per channel), `frequency`, `channels`, `bits`, `load` and `codec`. Duration is frames divided by frequency. Decoded PCM is frames × channels × bits / 8. The companion uses a **16-bit PCM scenario**. This is a modeling assumption. [Load modes](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/AudioClipLoadType.html) affect the in-memory representation. `DecompressOnLoad` counts PCM plus known buffers. `CompressedInMemory` requires `encodedPayload` and adds any known `bufferBytes`. `Streaming` counts only documented buffer bytes. Unsupported buffers and bitrates alone do not give total residency. `preload` affects the separate preload estimate. Simulated channel, bit-depth or frequency changes invalidate the previous encoded payload. `music` and `timingCritical` flag latency risk.
- `mesh` requires `vertices`, `indices`, `indexBits` (16 or 32), `strides` and `readable`. Buffers are vertices × sum of [stream strides](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/Mesh.GetVertexBufferStride.html) + indices × indexBits / 8 + known `blendBytes` and `extraWeights`. Additional weights must exclude data already in a vertex stream. `attributes` contain `name`, `format`, `dimension`, `stream` and optional `offset`. Each contribution is vertices × component count × component size. Strides already include these bytes and padding. Blend shape counts alone do not determine storage. CPU copy and any reported `animationBytes` stay distinguishable. Native animation size alone cannot establish decoded animation RAM.
- `video` has `width`, `height`, `seconds` and `bitRate` in bits per second. Resolution and bitrate rules use the selected profile. No codec cache or frame-buffer residency is assumed.

## Sessions

Schema `atlas.session`, origin `Editor` or `DevelopmentPlayer`. The recorder (`packages/com.syncollapse.atlas/Runtime/AtlasRecorder.cs`) samples about once per second. Play Mode captures allow up to ten minutes. A development player accepts `-atlas-record-seconds 1` through `3600` and optional `-atlas-inventory`. Counters are included only when available. The tool creates no network listener.

- `sample` requires consecutive `index` values from zero, nondecreasing `elapsedMs` and `frame`, and `scene`. Supply at least one of `usedBytes`, `reservedBytes`, `managedBytes`, `graphicsBytes`, `gcFrameBytes` and `collections`. Allocation refers to the sampled frame. Collection count is cumulative for generation zero in the companion. Graphics counters from [ProfilerRecorder](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/Unity.Profiling.ProfilerRecorder.html) are engine counters. Driver and device support vary.
- `inventory: true` permits following `object` rows with that `index`, distinct `id`, `name`, `type` and `nativeBytes`. `path` may be absent on a player. [GetRuntimeMemorySizeLong](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/Profiling.Profiler.GetRuntimeMemorySizeLong.html) provides native object size. It cannot identify exact VRAM or retained heap ownership. Optional `sharedBytes` and `retainedBytes` require a nonempty `method` from a suitable producer. The bundled companion does not derive them. Use [Memory Profiler](https://docs.unity3d.com/Packages/com.unity.memoryprofiler@1.1/manual/index.html) for independent heap investigations. Atlas does not parse proprietary snapshot files.
- Counts, means and peaks use available samples. Arithmetic means are per sample. Object IDs are local to their session. Appearing and disappearing IDs are observations between inventories. Loading inventory can perturb timing. A selected scene labels the active scene and does not attribute the entire process to it.
- Sustained growth is a review hypothesis. Require at least 12 complete used-memory points in one scene over at least 10 seconds with a collection count increase of at least two. Use windows of length `floor(n/3)` starting at zero, that length and `n − length`. Let a, b and c be the minima. Flag only `a < b < c` and `c − a ≥ max(4 MiB, floor(a/20))`. Changing scene or incomplete used counters suppress the signal. Reproduce with the same workload and inspect retained objects before diagnosing a leak.

## Rules, priority and plans

`atlas.profile` v1 is a UTF-8 JSON object up to 64 KiB, depth eight. Required fields are `schema`, `version` and `name`. For example, the profile below preserves timing, uses a 1024-pixel target and disables one heuristic.

```json
{
  "schema":"atlas.profile", "version":1, "name":"Studio preview",
  "platform":"Windows", "textureLimit":1024, "textureFormat":"BC3",
  "protectTiming":true, "disabled":["NoReferences"]
}
```

OptimizationProfiles (`src/Atlas.Engineering/Smart/OptimizationProfiles.cs`) defines thresholds, 33 rule identifiers, 11 preset strategies and valid values. Use the built-in editor to change audio, geometry, video, shader and regression limits, restrictions or `priorities`. Each weight is in [0, 100] with a positive total. Device budgets are separate project preferences.

A finding ID is the first 32 lowercase hex characters of SHA-256 over UTF-8 `rule + LF + platform + LF + key`. The key depends on the rule, for example GUID and local object ID for a known imported object. Ignoring a finding persists by ID within the project. A file exclusion applies to the path.

### Ranking

The exact ranking implementation (`src/Atlas.Engineering/Smart/Advice.cs`) normalizes evidence before applying weights.

- For each of source, local, build, CPU and GPU compute `u = min(1, log2(1 + max(0, bytes) / 1048576) / 10)`. Unknown benefit contributes zero utility but its byte value remains unknown.
- Confidence is 0 for insufficient, 0.25 for low, 0.5 for medium, 0.75 for high and 1 for confirmed. Risk, cost and quality impact each use 0, 0.5 and 1 in increasing order. Unknown risk incurs 1.
- Multiply each dimension by its weight. Add benefits and confidence, subtract risk, cost and quality. Divide by the sum of **all** weights, multiply by 100 and round to three decimals. Negative values are possible. The score orders review. It cannot authorize an action or predict a percentage improvement.
- Ties use priority then stable identifier. Sort by any individual dimension when it is the deciding constraint. Evidence includes at most 256 related paths per finding where indicated. No graph can rule out every late load through code, plugins, reflection, catalogs, Resources or streaming content.

The planner groups compatible actions by source path and object identity. Recovery and Editor changes require separate plans. The deterministic order is quarantine, texture size, texture encoding, disable mips, audio rate, audio load and mesh compression. Contradictory values, differing signatures, synthetic input, unreviewed Git or conflicts and affected pending files block execution. Combined CPU/GPU changes simulate a final object once. Per-file source, local and build savings take the maximum compatible value. Overlapping file groups are suppressed conservatively. Modeled benefits include manual proposals only in the selection column. Executable actions preserve source bytes. Local bytes refer to the project directory, excluding recovery storage. Output changes need a new build.

### Authorization and recovery

1. A reviewed plan is bound to its root, catalog scan, evidence revision, platform and Git state. Atlas rechecks access, paths, permissions, space, hashes and Git before authorization. The executable limit is 2,000 files. Recovery payloads are verified before consent under `Recovery/Smart/<plan>` in local application data.
2. Local operations (`src/Atlas.Engineering/Smart/LocalActions.cs`) require a closed project. Only eligible generated files can be quarantined. No directory or unreferenced asset is a target. The action journal and vault support individual or remaining restores. A conflicting destination requires manual review. An interrupted journal is reconciled on restart, without silent modification of originals.
3. An Editor request (`src/Atlas.Engineering/Smart/EditorActions.cs`) is `atlas.change` v1, up to 4 MiB, with a two-hour lifetime. It includes `kind` (apply or undo), `id`, `plan`, `projectKey`, `unity`, `platform`, `target`, `created`, `expires` and `files`. Each action includes the path, GUID, source and sidecar hashes, ordered changes, risk and optional restore hash. The root digest checks a path. A trusted operator still needs to approve the request. Review the project, Git and each change inside the Editor. Only use trusted local files.
4. The companion (`packages/com.syncollapse.atlas/Editor/AtlasChanges.cs`) checks the allowlist and current importer, saves recovery under `Library/SyncollapseAtlas/transactions`, reimports, checks GUIDs, source hashes, direct references and available import errors, then records a result. Preserve Library until reconciliation and undo are complete. Never assume that custom asset processors or side effects outside the target list can be restored by this protocol.
5. A matching `atlas.receipt` v1 under `Library/SyncollapseAtlas/receipts` carries request identity, success, result and per-file before/after state, hashes, references, import errors and native measurements. Atlas validates receipts up to 32 MiB, verifies files again and refreshes the index. Undo is separately reviewed. Keep an independent full backup. See the recovery chapter.
6. The actual result can be compared to a user-selected build pair. A new action event invalidates a stale comparison. Rebuild comparable targets and recapture runtime memory under the same workload. A delta alone cannot prove causality.

## Exported analyses

JSON exports are `atlas.analysis` v1 with `atlas`, `topic`, `title`, ISO `createdUtc`, `masked`, `language`, `context`, `limitations`, `charts` and `tables`. Tables contain named columns and rows. CSV preserves the separate report sections and guards spreadsheet formula prefixes. HTML is self-contained, with encoded values, local styles and no scripts or remote assets. A masked export replaces identifying strings with aliases. Inspect before sharing. Metrics, timestamps and unusual configurations may remain recognizable. Portable captures, optimizer profiles, requests, receipts, recovery vaults and local test logs are separate artifacts. Do not distribute them as masked reports.
