# Install SYNCOLLAPSE Atlas

This guide covers **1.3.0 Preview 1 for Windows x64**. The release targets Windows 11 and Windows 10 22H2. The operating system used for package validation was Windows 11 Pro build 26200. Windows 10 and other Windows configurations still need independent validation.

The application includes the .NET runtime, SkiaSharp, SQLite, FFmpeg, FFprobe, software codecs, a compact Git CLI and MeshKit for 3D files. AssetOptimizer works offline with no driver-specific encoder required. Hardware acceleration is optional. Use the entire installation folder, including MediaKit, MeshKit and GitKit. Local project browsing, analysis, backups and recovery work without installing an editor, SDK, command-line tools or an account. Allow room for the application, a growing index and any copies or backups you plan to make. Use local, writable storage.

Get the [Windows installer](https://github.com/hadqueddani/syncollapse-atlas/releases/download/v1.3.0-preview.1/SYNCOLLAPSE-Atlas-1.3.0-preview.1-win-x64.msi) or [portable ZIP](https://github.com/hadqueddani/syncollapse-atlas/releases/download/v1.3.0-preview.1/SYNCOLLAPSE-Atlas-1.3.0-preview.1-win-x64-portable.zip) from the [GitHub pre-release](https://github.com/hadqueddani/syncollapse-atlas/releases/tag/v1.3.0-preview.1). The [Unity Companion](https://github.com/hadqueddani/syncollapse-atlas/releases/download/v1.3.0-preview.1/SYNCOLLAPSE-Atlas-Companion-1.3.0-preview.1.tgz) is optional. GitHub's automatically generated source archives contain the build inputs.

## Check your download

This preview is **unsigned**. Windows may show an unknown publisher. Use only a copy obtained from a trusted source. If you cannot establish its origin, stop. Compare the SHA-256 digest with the published [SHA256SUMS.txt](https://github.com/hadqueddani/syncollapse-atlas/releases/download/v1.3.0-preview.1/SHA256SUMS.txt). In PowerShell, inside the download directory, run

```powershell
Get-FileHash -Algorithm SHA256 -LiteralPath '.\SYNCOLLAPSE-Atlas-1.3.0-preview.1-win-x64.msi'
Get-FileHash -Algorithm SHA256 -LiteralPath '.\SYNCOLLAPSE-Atlas-1.3.0-preview.1-win-x64-portable.zip'
Get-FileHash -Algorithm SHA256 -LiteralPath '.\SYNCOLLAPSE-Atlas-Companion-1.3.0-preview.1.tgz'
```

A matching digest detects changed bytes. It cannot authenticate the publisher on its own.

## Windows Installer

1. Close running copies of Atlas. If you previously installed a different build of this same preview, preserve local data and uninstall the older test build first.
2. Open the **.msi** and choose **Install**. The installer creates a per-user installation at `%LOCALAPPDATA%\Programs\SYNCOLLAPSE\Atlas`. It adds a Start menu shortcut. It does not modify Unity Hub or project folders.
3. Open **SYNCOLLAPSE Atlas** from Start. Choose **Create demo copy** to explore the included project in a separate directory. For Spanish, select **Settings → Language → Español → Save**.
4. Open **Settings → Local data** to find the catalog. The default is `%LOCALAPPDATA%\SYNCOLLAPSE\Atlas`. Only one instance uses each catalog at a time.

To repair, run the same MSI and select **Repair**. To remove Atlas, close it and use Windows **Installed apps** or **Apps & features**. Keep a private copy of your data first. The installer leaves your project folders, catalog, recovery payloads and backups alone. Removable local packages used by Unity should live outside the program directory.

Keep the default Windows Installer location. For a different drive, use the portable ZIP. In a test with a command-line override to a second drive, Windows Installer reported permission errors on its rollback files. Do not change system folder permissions to work around that issue.

## Portable ZIP

1. Extract the entire ZIP to a private writable folder outside all Unity projects. Keep all libraries, the `Extras`, `MediaKit`, `GitKit` and `Documentation` folders, the licenses and `portable.flag` together.
2. Run **Atlas.Desktop.exe** from the extracted directory. The catalog goes into **Data** beside the executable. The MSI and portable editions have separate catalogs.
3. Before moving a portable installation, close Atlas. Preserve the complete Data directory if you want the catalog and recovery payloads. Absolute project, backup and tool paths may need updating on a different machine. Do not send a used portable folder to someone else.

## Check a local installation

Open AssetOptimizer and choose **Check capabilities**. The right panel lists the CPU encoders, working hardware encoders and available output formats. If files are missing, repair the MSI or extract a fresh portable copy. To run a diagnostic from PowerShell in the program folder, run `.\Atlas.Desktop.exe --verify-installation | Out-String`. A successful run returns JSON with `ok` set to true, three verified conversions and an `engineering` result. It imports nine build and memory captures, compares the Station players, reads a session, estimates memory, builds a read-only preview and writes a masked HTML report. The nested `engineering.advanced` result verifies four performance recordings, a captured asset load, a scene property change, a simulation with disabled rules and the reduction and reimport of the marker model. It uses an isolated temporary catalog and a copy of Signal Harbor. No personal project, existing catalog or Unity installation is needed.

## Keep your workspace when upgrading

Close Atlas and keep a private copy of the **entire** workspace, including recovery files, before changing versions. Resolve pending changes in Unity first. Launch the new version with your existing catalog to retain registered projects and settings. The engineering evidence store is created alongside the original database. Atlas does not require deleting old databases. For a portable upgrade, extract into a new folder, then copy your closed Data directory before first use. Avoid running two versions against the same state.

Keep any package referenced by Unity outside the installed application directory. Update an existing companion through Unity on your own schedule. A previous build of the companion can continue to provide the legacy snapshot. Use the matching 1.2 companion for the new commands. Create a new demo copy to get the added scene, resources and reports.

## Optional tools

| Tool | Used for | Setup |
| --- | --- | --- |
| Matching Unity Editor | Opening or explicitly rebuilding a trusted project | Atlas checks the version recorded in ProjectSettings. Select the parent of version directories or a single installation folder in Settings. |
| Unity companion | AssetDatabase snapshots, builds, imported memory inventory, optional recording, LOD groups and importer review | Keep the separate TGZ in a stable location and install it from tarball in Unity Package Manager. You can also copy Extras/com.syncollapse.atlas outside Atlas and install that copy from disk. |
| Full Git for Windows | LFS, user credential managers, shell hooks and custom repository workflows | Atlas checks standard Git locations and falls back to its own Git CLI. Select a trusted executable in Settings if necessary. |
| Custom FFmpeg | Optional alternative codecs | Leave the path blank for the included engine. A custom trusted directory must contain both ffmpeg.exe and ffprobe.exe. |

Use the application menu **Settings → Documentation** for the complete offline guide. No setup step changes the Unity version in a project.
