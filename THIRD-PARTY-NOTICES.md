# SYNCOLLAPSE Atlas · Third-party notices

Distribution reviewed for the self-contained Windows x64 build of 1.0.0 RC 1. Atlas ships unmodified open-source libraries. Each component remains subject to its own terms. Keep this file, the **licenses** directory and the dependency inventory with all copies. No endorsement or affiliation is implied.

| Included component | Version | License and accompanying material |
| --- | --- | --- |
| Microsoft.NETCore.App.Runtime.win-x64, app host and standard libraries | 10.0.16 | [MIT](licenses/Dotnet-MIT.txt), [runtime notices](licenses/Dotnet-NOTICES.txt), [source](https://github.com/dotnet/runtime) |
| Microsoft.Extensions.DependencyInjection and Abstractions | 10.0.16 | [MIT](licenses/Dotnet-MIT.txt), [notices](licenses/Microsoft.Extensions-NOTICES.txt) |
| Microsoft.Data.Sqlite and Core | 10.0.16 | [MIT](licenses/Dotnet-MIT.txt), [source](https://github.com/dotnet/efcore) |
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

**Separately installed tools.** Unity Editor, Unity Hub, Git, Git LFS, FFmpeg, the .NET SDK, Windows SDK, OS fonts, xUnit and test infrastructure are not included in the Windows application. Their own licenses and applicable codec or platform terms govern separate use. No third-party music, font files or stock artwork are bundled. Signal Harbor uses original scripts, audio, materials, texture and Unity-authored scene data. Its package manifest references built-in Unity modules resolved by a separately installed editor. Atlas is independent software by SYNCOLLAPSE.
