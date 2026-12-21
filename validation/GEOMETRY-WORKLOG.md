# Mesh Optimizer · implementation and validation

Continued from [Advanced Engineering Tools](ADVANCED-WORKLOG.md).

## Native runtime

Compiled x64 in Release with the Windows SDK and MSVC. `tools/MeshKit/Build.ps1` validates all three upstream source artifacts by digest, extracts pinned sources, statically links the required translation units and regenerates third-party notices. `dumpbin /dependents` returned KERNEL32.dll. The identification command returned meshoptimizer 1.3 and ufbx 0.25.0. Both dependencies offer MIT licensing (Atlas chooses MIT for ufbx). Source URLs, commits, license files, worker sources and output digest accompany the portable runtime.

Chose isolated native parsing of FBX/OBJ and triangle operations over binding the entire Assimp format matrix. glTF is owned by managed code to make supported attributes, compression and validation explicit. The worker reads only bytes on private stdin, with ufbx file I/O disabled. The Windows job limits memory and child count. It is not a full OS security sandbox.

## OBJ & FBX

Added a content-pinned executable copied transitively to .NET build outputs. The loader checks it while holding a read handle, verifies every returned count, float and index and handles timeout and cancellation by terminating the child. Stdio requests reuse the same worker for a sequence of parts. Source files and allowed local companion files are read with a fixed budget and a SHA-256 manifest. OBJ material paths are resolved relative to the material library. External links, network URIs and upward path segments are rejected. Missing or unsupported images remain unavailable.

`mesh-native-a.trx` passed all nine tests including a centimetre-scale, translated ASCII FBX, textured OBJ, untrusted worker digest, codec round trip, cancellation, invalid index, malformed file, missing geometry and path escapes. Formats with animations or additional vertex channels are protected. Baked transforms and material approximations are represented explicitly.
