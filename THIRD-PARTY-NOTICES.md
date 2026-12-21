# SYNCOLLAPSE Atlas · Third-party notices

Inventory for SYNCOLLAPSE Atlas 1.3.0 Preview 1 on Windows x64. Atlas includes open-source libraries and independent command-line programs. Each component remains subject to its own terms. Keep this file, the **licenses** directory and the dependency inventory with all copies. No endorsement or affiliation is implied.

| Included component | Version | License and accompanying material |
| --- | --- | --- |
| Microsoft.NETCore.App.Runtime.win-x64, app host and standard libraries | 10.0.16 | [MIT](licenses/Dotnet-MIT.txt), [runtime notices](licenses/Dotnet-NOTICES.txt), [source](https://github.com/dotnet/runtime) |
| Microsoft.Extensions.DependencyInjection and Abstractions | 10.0.16 | [MIT](licenses/Dotnet-MIT.txt), [notices](licenses/Microsoft.Extensions-NOTICES.txt) |
| Microsoft.Data.Sqlite and Core | 10.0.16 | [MIT](licenses/Dotnet-MIT.txt), [source](https://github.com/dotnet/efcore) |
| Microsoft.CodeAnalysis.CSharp and Microsoft.CodeAnalysis.Common (Roslyn) | 5.13.0 | [MIT](licenses/Roslyn/Roslyn-MIT.txt), [notices shipped by both packages](licenses/Roslyn/ThirdPartyNotices.rtf), [source](https://github.com/dotnet/roslyn/tree/efce03834f5f09f0113627c85de5a2fab93c0950) |
| Avalonia, Avalonia.Win32, Avalonia.Skia, Avalonia.HarfBuzz, Avalonia.Themes.Fluent and Avalonia.Remote.Protocol | 12.2.2 | [MIT](licenses/Avalonia-MIT.txt), [notices](licenses/Avalonia-NOTICE.md), [source](https://github.com/AvaloniaUI/Avalonia/tree/544998eebf83ef4682b3201b40118a5554f9a69d) |
| Avalonia.Angle.Windows.Natives | 2.1.27548.20260419 | [ANGLE BSD-style license](licenses/ANGLE-LICENSE.txt), [source](https://github.com/AvaloniaUI/angle/tree/1c89805903c1482166356d3b950d474973180e61) |
| CommunityToolkit.Mvvm | 8.4.2 | [MIT](licenses/CommunityToolkit-MIT.md), [notices](licenses/CommunityToolkit-NOTICES.txt), [source](https://github.com/CommunityToolkit/dotnet) |
| MicroCom.Runtime | 0.11.7 | [MIT](licenses/MicroCom-MIT.txt), [source](https://github.com/kekekeks/MicroCom/tree/cd2fa3c89525fbe7b46bd13f9ec8c77bd829e815) |
| NAudio.Core and NAudio.WinMM | 2.4.0 | [MIT](licenses/NAudio-MIT.txt), [source](https://github.com/naudio/NAudio/tree/7c855e6737435f781dcbac782930a0de7a13cb2b) |
| HarfBuzzSharp and HarfBuzzSharp.NativeAssets.Win32 | 8.3.1.3 | [MIT](licenses/HarfBuzzSharp-MIT.txt), [native notices](licenses/HarfBuzzSharp-NOTICES.txt), [source](https://github.com/dotnet/SkiaSharp/tree/2888c737ad016d584c74525e2d35db5097ea8576) |
| SkiaSharp and SkiaSharp.NativeAssets.Win32 | 3.119.4 | [MIT](licenses/SkiaSharp-MIT.txt), [native notices](licenses/SkiaSharp-NOTICES.txt), [binding source](https://github.com/dotnet/SkiaSharp/tree/f568ac94dd768ef9a2f593537cfde2dd0d348ef5), [Skia source](https://github.com/mono/skia/tree/7dbfc07dd33181f84e0958afb7ee805c6c769f0b) |
| Wuffs in the upstream Skia source configuration | e3f919c | [Apache 2.0](licenses/Wuffs-LICENSE.txt), [source](https://github.com/google/wuffs-mirror-release-c/tree/e3f919ccfe3ef542cfc983a82146070258fb57f8) |
| SQLitePCLRaw.core, bundle_e_sqlite3, lib.e_sqlite3 and provider.e_sqlite3 | 2.1.14 | Copyright 2014–2024 SourceGear, LLC. [Apache 2.0](licenses/Apache-2.0.txt), [package](https://www.nuget.org/packages/SQLitePCLRaw.lib.e_sqlite3/2.1.14) |
| SQLite database engine | embedded via e_sqlite3 | [SQLite public-domain dedication](https://www.sqlite.org/copyright.html) |

**Dependency inventory.** The published build also contains **licenses/runtime-packages.json** generated from the resolved Windows publish graph. The supplied native notices are retained intact. Some upstream notices cover optional tools or codecs outside this particular configuration. Refer to the [Skia build rules](https://github.com/mono/skia/blob/7dbfc07dd33181f84e0958afb7ee805c6c769f0b/BUILD.gn) and [Windows build recipe](https://github.com/dotnet/SkiaSharp/blob/f568ac94dd768ef9a2f593537cfde2dd0d348ef5/native/windows/build.cake) when reviewing an updated version.

## Static geometry and code analysis

The supplied `MeshKit/Atlas.Mesh.exe` contains two statically linked open-source libraries. The worker reads geometry and indexed buffers. The viewport, glTF, PLY, STL and COLLADA support use the Atlas managed implementation. The glTF format is documented by [Khronos](https://registry.khronos.org/glTF/specs/2.0/glTF-2.0.html).

| Included in the worker | Version | License and accompanying material |
| --- | --- | --- |
| meshoptimizer | 1.3 | [MIT](licenses/MeshKit/meshoptimizer-1.3-MIT.md), [source](https://github.com/zeux/meshoptimizer/tree/9e1f07b159d3cb777f1c67ed31fc11fd117986f4) |
| ufbx | 0.25.0 | [MIT, alternative A](licenses/MeshKit/ufbx-0.25.0.txt), [source](https://github.com/ufbx/ufbx/tree/29903ab594e6c569e41ec1bf683aff23a5356116) |

Preserve the copyright, permission and warranty notices for the MIT components, including Roslyn and both geometry libraries, in copies and substantial portions. The native Windows worker was built with the MSVC release toolchain and static runtime. Redistribution of Microsoft runtime code is subject to the applicable [Visual Studio terms](https://learn.microsoft.com/en-us/visualstudio/releases/2022/redistribution). No Visual Studio installer or SDK is bundled. The [Microsoft.CodeAnalysis.Analyzers 5.9.0](https://www.nuget.org/packages/Microsoft.CodeAnalysis.Analyzers/5.9.0) package is a build input. Independent glTF validation tools run only in the QA environment. Neither is installed with Atlas.

## FFmpeg, FFprobe and media libraries

This software uses [FFmpeg](https://ffmpeg.org/) 8.1.4 under the GNU Lesser General Public License version 2.1 or later. The FFmpeg executables, their replaceable DLLs and the codec inputs are distributed together as MediaKit. The desktop launches them as separate processes. This configuration omits GPL-only and nonfree components and uses only the file and pipe protocols. No source modifications were made to FFmpeg or LAME. See the [license](licenses/MediaKit/FFmpeg-LGPL-2.1.txt), [component notes](licenses/MediaKit/FFmpeg-LICENSE.md) and [upstream guidance](https://ffmpeg.org/legal.html).

| Included component | Version | License material |
| --- | --- | --- |
| LAME MP3 encoder, credited to the [LAME Project](https://lame.sourceforge.io/), `www.mp3dev.org` | 3.100 | [GNU Library GPL](licenses/MediaKit/lame-3.100-COPYING.txt) and [authors’ guidance](licenses/MediaKit/lame-3.100-LICENSE.txt) |
| Xiph.Org Ogg, Vorbis and Opus | 1.3.6, 1.3.7, 1.6.1 | [Ogg](licenses/MediaKit/libogg-1.3.6-COPYING.txt), [Vorbis](licenses/MediaKit/libvorbis-1.3.7-COPYING.txt), [Opus](licenses/MediaKit/opus-1.6.1-COPYING.txt) |
| WebP | 1.6.0 | [BSD](licenses/MediaKit/libwebp-1.6.0-COPYING.txt), [patents](licenses/MediaKit/libwebp-1.6.0-PATENTS.txt) |
| libvpx | 1.16.0 | [BSD](licenses/MediaKit/libvpx-1.16.0-LICENSE.txt), [patents](licenses/MediaKit/libvpx-1.16.0-PATENTS.txt) |
| libaom | 3.13.3 | [BSD](licenses/MediaKit/libaom-3.13.3-LICENSE.txt), [patents](licenses/MediaKit/libaom-3.13.3-PATENTS.txt) |
| OpenH264 built from Cisco source | 2.6.0 | [BSD](licenses/MediaKit/openh264-2.6.0-LICENSE.txt) |
| Kvazaar | 2.3.2 | [BSD](licenses/MediaKit/kvazaar-2.3.2-LICENSE.txt) |
| NVIDIA codec API headers | 12.2.72.0 | [Header notice](licenses/MediaKit/NVIDIA-headers.txt). The graphics driver is supplied by the system. |
| zlib | 1.3.2 | [zlib license](licenses/MediaKit/zlib-1.3.2-LICENSE.txt) |

`MediaKit/MediaKit-source.tar` is provided with every Windows copy. It contains the corresponding sources, related build and relink scripts, configuration, checksums and upstream locations. The OpenH264 input omits test media only. The codec inputs are linked into the shared build. To modify them, extract the archive on an x86-64 Linux build host, follow its README and run `bash build.sh` from the extracted directory. The resulting programs and replaceable libraries are in `install/atlas/bin`. Settings also accepts a trusted alternative FFmpeg pair. The third-party notices for bundled subcomponents are under `licenses/MediaKit` and in the corresponding sources. All applicable rights to use, study, modify, relink, replace and redistribute these programs and to reverse engineer for debugging such modifications are preserved. They are supplied without warranty under the terms of their respective licenses.

Software licenses and patent rights are separate. Check applicable codec rights for the audience, territories and distribution model, including AVC, HEVC and AAC. This independently compiled OpenH264 build does not receive Cisco’s royalty coverage for its own binary module. See the [Cisco FAQ](https://www.openh264.org/faq.html).

## Independent Git command-line tools

SYNCOLLAPSE modified `connect.c` from [Git for Windows v2.56.1.windows.2](https://github.com/git-for-windows/git/tree/v2.56.1.windows.2) on 20 December 2026. The `.atlas.1` variant runs standard local upload and receive services with built-in Git subcommands and separate arguments to work without a POSIX shell. This is a custom build. The separate Git executables are distributed under [GPL version 2](licenses/GitKit/Git-GPL-2.txt), without warranty. Atlas communicates with them by command line. Included materials cover [reftable](licenses/GitKit/reftable.txt), [sha1dc](licenses/GitKit/sha1dc.txt), [curl 8.24.0](licenses/GitKit/curl.txt) and [zlib 1.3.2](licenses/GitKit/zlib.txt).

`GitKit/GitKit-source.tar` accompanies the Windows distribution. It contains the upstream sources, dated modification, dependency sources, checksums and complete build scripts for the distributed variant. Extract the archive and follow its README to rebuild offline. Preserve the GPL rights of users who receive copies, including source access and redistribution. Both kits include runtime material covered by the [MinGW-w64 and winpthreads notices](licenses/MediaKit/MinGW-w64-and-winpthreads.txt), [GCC runtime exception](licenses/MediaKit/GCC-runtime-and-exception.txt) and [associated license](licenses/MediaKit/GPL-3-runtime.txt).

**Separately installed tools.** Unity Editor, Unity Hub, a full Git for Windows installation, Git LFS, any replacement FFmpeg build, the .NET SDK, Windows SDK, OS fonts, xUnit and test infrastructure are not included in the Windows application. Their own licenses and applicable codec or platform terms govern separate use. No third-party music, font files or stock artwork are bundled. Signal Harbor uses original scripts, audio, materials, texture and Unity-authored scene data. Its package manifest references built-in Unity modules resolved by a separately installed editor. Atlas is independent software by SYNCOLLAPSE.
