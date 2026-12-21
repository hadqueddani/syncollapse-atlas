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
