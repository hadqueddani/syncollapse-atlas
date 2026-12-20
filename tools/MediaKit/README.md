# Atlas MediaKit · Windows x64

A standalone FFmpeg 8.1.4 and FFprobe build with replaceable shared libraries. The Atlas desktop uses local files and pipes through a process boundary. This build enables neither GPL-only components nor nonfree code. Its configured protocols are file and pipe. NVENC uses the driver already provided by a compatible system. All primary video codecs also have CPU encoders.

## Rebuild offline

Use a clean x86-64 Linux directory without spaces. Tools used in the reference build include Bash, GNU tar, xz, gzip, coreutils, make, GNU sed and awk, host GCC, MinGW-w64 x86-64 POSIX GCC and G++, binutils, NASM, autoconf, automake, libtool, pkg-config, Perl, Python 3, CMake and Ninja. No Atlas checkout or Windows SDK is required to rebuild these tools.

1. Extract `MediaKit-source.tar` and change to `MediaKit-source`.
2. Run `JOBS=6 bash build.sh`. It checks the packaged sources and builds the codecs before FFmpeg. Check the corresponding file under `logs` if a component fails.
3. Use all EXEs and DLLs from `install/atlas/bin` together. Preserve the distributed originals when testing a replacement. You can also select a compatible pair using the custom path in Settings.

The exact configure and compiler flags are in `codecs.sh` and `ffmpeg.sh`. There are no source patches to FFmpeg or LAME. Static codec inputs can be modified and relinked by rebuilding the tools. Original upstream URLs and digests are in `urls.txt` and `upstream.sha256`. Packaged sources have their own manifest, `SOURCES.sha256`. The OpenH264 source archive omits only the optional `res` test video directory. All codec source code is included. The FFmpeg release signature is included for independent verification against the project key. Toolchain versions, paths, timestamps and generated configuration strings can affect binary hashes.

To prepare a new source and binary bundle, place the original upstream archives and the FFmpeg release signature in `sources` alongside the finished `install` tree. Run `bash /path/to/assemble.sh /path/to/vendor/MediaKit`. Review and test the resulting manifest before release.

See the Atlas third-party notices and `licenses/MediaKit` for terms and patent considerations. No proprietary video driver is shipped.
