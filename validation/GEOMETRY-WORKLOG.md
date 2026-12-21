# Mesh Optimizer · implementation and validation

Continued from [Advanced Engineering Tools](ADVANCED-WORKLOG.md).

## Native runtime

Compiled x64 in Release with the Windows SDK and MSVC. `tools/MeshKit/Build.ps1` validates all three upstream source artifacts by digest, extracts pinned sources, statically links the required translation units and regenerates third-party notices. `dumpbin /dependents` returned KERNEL32.dll. The identification command returned meshoptimizer 1.3 and ufbx 0.25.0. Both dependencies offer MIT licensing (Atlas chooses MIT for ufbx). Source URLs, commits, license files, worker sources and output digest accompany the portable runtime.

Chose isolated native parsing of FBX/OBJ and triangle operations over binding the entire Assimp format matrix. glTF is owned by managed code to make supported attributes, compression and validation explicit. The worker reads only bytes on private stdin, with ufbx file I/O disabled. The Windows job limits memory and child count. It is not a full OS security sandbox.

## OBJ & FBX

Added a content-pinned executable copied transitively to .NET build outputs. The loader checks it while holding a read handle, verifies every returned count, float and index and handles timeout and cancellation by terminating the child. Stdio requests reuse the same worker for a sequence of parts. Source files and allowed local companion files are read with a fixed budget and a SHA-256 manifest. OBJ material paths are resolved relative to the material library. External links, network URIs and upward path segments are rejected. Missing or unsupported images remain unavailable.

`mesh-native-a.trx` passed all nine tests including a centimetre-scale, translated ASCII FBX, textured OBJ, untrusted worker digest, codec round trip, cancellation, invalid index, malformed file, missing geometry and path escapes. Formats with animations or additional vertex channels are protected. Baked transforms and material approximations are represented explicitly.

## Managed readers

Implemented glTF 2.0 and GLB with shared and interleaved buffers, sparse accessors, PBR bindings, sampler state, primitive strips/fans, local resources, quantized attributes and EXT/KHR meshopt decoding. Reject unsupported required extensions including Draco. The active scene is flattened to parts in right-handed coordinates, with inverse-transpose normals and corrected reflected winding. Inspection records animation, skin, morph and additional channel flags without dropping protected data through export. Also implemented ASCII/binary STL, PLY (ASCII and both binary byte orders), and a COLLADA static subset with units, up axis, matrix hierarchy, material bindings and protected controllers. DTDs, external XML resources and cyclic hierarchies are rejected.

`mesh-gltf-a.trx` passed 19 filtered tests and `mesh-read-a.trx` passed 25. Checked sparse UVs, explicit strides, negative determinant, ordered matrix and metric units, triangulation of concave faces, vertex colors, corrupted ranges, hierarchy cycles, DTDs and path escapes. Original generated inputs only. Reference documents include the [glTF 2.0 specification](https://registry.khronos.org/glTF/specs/2.0/glTF-2.0.html), [COLLADA 1.4](https://www.khronos.org/files/collada_spec_1_4.pdf), [PLY](https://gamma-web.iacs.umd.edu/POWERPLANT/papers/ply.pdf) and [binary STL](https://www.loc.gov/preservation/digital/formats/fdd/fdd000505.shtml).

## Topology and reduction

Inspections classify faces, welded edges, UV/normal/attribute discontinuities, unused and redundant vertices, material and part overlap, disconnected bindings, high triangle counts and source limitations. A fixed sample of affected vertices accompanies each finding. Large edge sorts use cancellable block merges. Read-only source arrays are shared, while simplification returns a new model. Static simplification uses meshoptimizer's attribute-aware quadric metric with a relative tolerance. Optional constraints protect border vertices, crease lines and 26 support directions, submesh boundaries, seam splits, full parts and spherical regions. The ten presets include editable reduction and buffer flags. Alpha-blended parts skip cache and overdraw reordering. LOD steps each derive from the original, with decreasing screen thresholds and independent inspection distances.

`mesh-ops-a.trx` passed all 30 filtered tests. Coverage includes the 8,192-triangle planar grid against a 1,800 target, position-locked regions, full buffer identity at splits, removal of exact zero-area faces, four levels, culling, invalid transitions and protected models. An error tolerance is an algorithm input, not proof of a surface-distance bound or an FPS improvement.

## Output formats and independent validation

New-copy only. OBJ emits relative MTL and image references, supporting RGB vertex colors while rejecting unrepresentable channels. glTF/GLB write indexed geometry, sampler/PBR data, optional normalized integer normals/tangents with KHR_mesh_quantization and compatible color/UV packing, and optional EXT_meshopt_compression. Compressed indices preserve exact corner order. Generated levels are re-opened and their geometry, supported channels, material bindings and images checked. Atlas locks in the digests seen at reimport, checks source plus companions before and after work, then publishes a verified directory with an atlas-geometry.json manifest. Cancellation removes only owned staging files by file identity.

Initial test compilation lacked an Infrastructure import. Fixed it. `mesh-write-b.trx` passed 8 output tests. `mesh-write-c.trx` passed all 40 filtered tests including the output mutation window and preservation of a foreign file, same-size/mtime sidecar mutation, insufficient space, Unicode paths, duplicate destination, OBJ colors, LOD and cancellation.

Run `tools/MeshKit/Check.ps1 -Run mesh-write-c` after the filtered test with ATLAS_CAPTURE set. QA dependencies are isolated under artifacts, locked with integrity hashes and installed with scripts disabled. Khronos Validator reported 0 errors and 0 warnings on all eight glTF outputs. Its informational notices include unsupported extension on compressed cases and unused synthetic attributes. A separate glTF Transform + WebAssembly decoder check opened all eight, confirmed valid indices and exact counts, including 2048/1330/716/306 LOD triangles.

## Deviation and viewport

Implemented a two-way surface sampler with a bounding volume hierarchy and a bounded traversal budget. Samples test corners and face centroids against the other surface. Missing face measurements use an explicit sentinel. The sampled peak and RMS are distinct from the simplifier estimate and are not a certified Hausdorff bound. `mesh-distance-a.trx` passed 6 geometry tests, including translated and coincident planes of different triangle counts.

The renderer uses Numerics, a depth and ID buffer, perspective-correct interpolation, clipped triangles, texture wrapping, a world-space grid, nine shading modes, full picking, synchronized panels and overlay/silhouette/wire comparisons. A bounded CPU path avoids dependencies on the host graphics API and works in headless QA. Only static studio material parameters are interpreted, not Unity shaders. Color, hit and depth storage are pooled. Fixed a dotted horizon grid by calculating its screen-space derivatives and added four-sample resolution when the still frame fits the pixel and triangle budget. FrameSurface copies only active rows from a pooled buffer. `mesh-render-a.trx` passed all 4 tests.

## Original geometry sample

`dotnet run --project tools/EngineeringLab -c Release -- advanced beacon` generates Breakwater and Nearshore from primitives with shared Waterline texture. See `artifacts/Advanced/beacon-622ef4a4bb/Breakwater-comparison.png`. Mobile reduced 36,248 triangles to 17,026 and retained all 3,240 on the smaller marker under the same constraints. Real Unity batch lab `Atlas130ModelsA` returned success and 36,248 / 3,240 triangles. Unity imported 25,904 / 3,247 vertices and 7 / 6 material submeshes, whereas Atlas read 24,954 / 3,017 vertices and 17 / 15 named parts. These are different domains of evidence. New sample meta files were generated by Unity in that disposable copy.

## Cross-service facts

Added a shared GeometryEvidence adapter to application DI. Rule predicates receive triangle counts and vertex/index buffer estimates from real imports. Model similarity compares four depth views of normalized geometry, separate from byte-identity matches. Referenced .bin metadata invalidates cached shapes. PLY is indexed as a model. `shape-link-a.trx` passed eight tests including real FFmpeg, a changed glTF buffer, an OBJ shape pair and a model-triangle rule using the desktop service graph.

## AssetOptimizer queue and recovery

MediaStore schema 3 adds queue rows and named recipes for models and reuses preferences. MediaQueue shares the same session gate, active IDs, pause, cancellation, file lease, SQLite WAL and batch writer across workloads. Geometry is processed serially, loaded on demand after validating source and companion digests. Original folder structure can be preserved. Priority changes invalidate a reviewed plan, paths are fixed before execution and the plan can be claimed once. Interrupted copy-only jobs are not automatically restarted. Files from a completed rename must all match journal digests before a recovered result is offered for review. The staging cleanup recognizes a specific file ID and birth time. History retention is adjustable. `mesh-queue-a.trx` passed all 14 filtered queue and resilience tests including existing media cases, schema migration, partial output interruption and altered published manifest.

## Standalone Mesh Optimizer, Avalonia UI

The shared `MeshViewer` and `MeshCanvas` run Studio mode, selection, A/B compositing and surface measurements off the UI thread, coalescing pointer input. AssetOptimizer has a Models route (Ctrl+Shift+8), media summary, named panel, 3D queue/history and model file routing. The file inspector and evidence links open local geometry. `ModelsModel` binds presets, individual targets, region masks, editable screen-relative LODs, camera simulation, diagnostics, explicit copy approval and output verification to the same journal. Masked HTML/CSV/JSON includes real observations. Exports with incompatible materials or animation are blocked. Region masks stay local to a specific input, including on retry. Unsupported animated data remains inspection only.

`model-ui-a` found a stale combo selection restoring Shaded when Surface Error became available. The viewer now advertises the new item collection before selecting the mode. The accessibility check then identified the nested spinner buttons and edit boxes in a deferred template. `Measurement` associates the formatted fields with localized automation names after arrangement. `model-ui-d.trx` passed both window flows. English/dark and Spanish/light captures exercised actual pointer orbit, center picking, surface error, geometric locks, 5-level table editing, camera LOD and culling, cancellation at review, actual 4-level GLB export, a changed-source failure and explicit retry, profile persistence and masked report exports. Captures in `artifacts/Advanced/captures/model-ui-d`. Repeated settings shortcuts are now hidden with the inspector docked.

The extended run `model-ui-links.trx` passed 57/57 geometry, navigation, usage and legacy optimizer tests, including the existing 250-file batch and sidebar at 100–200%. The media home now reads pending 3D counts and sizes from the shared store. Mesh imports, inspection from Assets and cross-links use the guarded input reader.

## 3D Project Diff

`GeometryChanges` supplies an isolated, size-limited in-memory version resolver to `GeometryEngine`. OBJ libraries, images and glTF buffers come from each version and pass through the existing digest reader. No external format decoder sees the live project. The history command checks the original fingerprints and the output’s dependencies against the verified journal before displaying a standalone Project Diff, even without a registered project. The viewer and masked reports compare file size, triangle and vertex changes, estimated buffers, available channels and optional sampled distances.

`model-diff-a` caught an expectation mismatch. File size changes fail immediately with an I/O error. The new test also edits equal-size bytes and restores timestamps so the content digest must reject the file. `model-diff-b.trx` passed both cases plus Git and backup sidecar isolation. `model-ui-diff.trx` passed 6/6 including the existing Diff workflow. Reviewed `Eng-Diff-model` (red triangle versus blue quad) and `Eng-Mesh-result-diff` (36,248 → 17,040, 52.99% reduction at the tested LOD2). Different file origins or units require visual review before interpreting a distance.

## Optional native Unity LODGroup

The sidecar in an export folder is opt-in. A shared bounded reader checks the full SHA-256 envelope, counts, finiteness and indices before Unity allocates meshes. The importer creates a static GameObject with LODGroup and child renderers. It mirrors X, reverses winding, translates UV origin and creates approximate pipeline materials from base colors and optional decoded base color maps. No writes inside Assets by Atlas. See the inspector for material and channel limits. Reviewed Unity 6000.3 [SetLODs](https://docs.unity3d.com/6000.3/Documentation/ScriptReference/LODGroup.SetLODs.html), [screen height](https://docs.unity3d.com/6000.3/Documentation/ScriptReference/LOD-screenRelativeTransitionHeight.html) and [sub-asset IDs](https://docs.unity3d.com/6000.3/Documentation/ScriptReference/AssetImporters.AssetImportContext.AddObjectToAsset.html).

`lod-group-a.trx` passed 14/14 export and reader cases, including hostile bytes. The `Atlas130LodA` Unity lab imported an actual 3,555,963-byte Model.atlaslod created by the tests. The four levels matched the Atlas manifest twice (36,248 / 25,864 / 17,040 / 11,864 triangles at 60 / 30 / 15 / 2% with 17 renderers per level). The 68 mesh IDs remained stable on reimport. Eight albedo texture bindings checked. The same isolated run generated 19 synthetic note imports. `advanced imports Atlas130LodA` replayed all 16 retained slots through AutomationWatch and RulePlanner exactly once, with the expected 16 matches and no invalid signals (`imports-83bfe57430`).

See [Integration, safety and delivery](INTEGRATION-WORKLOG.md) for the combined validation with Signal Harbor, long workloads, packaging and visual review.
