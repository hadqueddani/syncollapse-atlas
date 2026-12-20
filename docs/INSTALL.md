# Install SYNCOLLAPSE Atlas

This guide covers **1.1.0 RC 1 for Windows x64**. The release targets Windows 11 and Windows 10 22H2. The operating system used for package validation was Windows 11 Pro build 26200. Windows 10 and other Windows configurations still need independent validation.

The application includes the .NET runtime, SkiaSharp, SQLite, FFmpeg, FFprobe, software codecs and a compact Git CLI. AssetOptimizer works offline with no driver-specific encoder required. Hardware acceleration is optional. Use the entire installation folder, including the two tool directories. Local project browsing, analysis, backups and recovery work without installing an editor, SDK, command-line tools or an account. Allow room for the application, a growing index and any copies or backups you plan to make. Use local, writable storage.

## Check your download

This release candidate is **unsigned**. Windows may show an unknown publisher. Use only a copy obtained from a trusted source. If you cannot establish its origin, stop. Compare the SHA-256 digest with a trusted copy of `SHA256SUMS.txt`. In PowerShell, inside the download directory, run

```powershell
Get-FileHash -Algorithm SHA256 -LiteralPath '.\SYNCOLLAPSE-Atlas-1.1.0-rc.1-win-x64.msi'
Get-FileHash -Algorithm SHA256 -LiteralPath '.\SYNCOLLAPSE-Atlas-1.1.0-rc.1-win-x64-portable.zip'
```

A matching digest detects changed bytes. It cannot authenticate the publisher on its own.

## Windows Installer

1. Close running copies of Atlas. If you previously installed a different build of this same RC, preserve local data and uninstall the older test build first.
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

Open AssetOptimizer and choose **Check capabilities**. The right panel lists the CPU encoders, working hardware encoders and available output formats. If files are missing, repair the MSI or extract a fresh portable copy. To run a diagnostic from PowerShell in the program folder, run `.\Atlas.Desktop.exe --verify-installation | Out-String`. A successful run returns JSON with `ok` set to true and three verified conversions. The diagnostic uses a temporary folder and generated content. It does not open your catalog or Unity projects.

## Optional tools

| Tool | Used for | Setup |
| --- | --- | --- |
| Matching Unity Editor | Opening a trusted project | Atlas checks the version recorded in ProjectSettings. Select the parent of version directories or a single installation folder in Settings. |
| Unity companion | Editor observations and direct dependencies | Copy Extras/com.syncollapse.atlas outside Atlas and install that copy from disk in Unity Package Manager. |
| Full Git for Windows | LFS, user credential managers, shell hooks and custom repository workflows | Atlas checks standard Git locations and falls back to its own Git CLI. Select a trusted executable in Settings if necessary. |
| Custom FFmpeg | Optional alternative codecs | Leave the path blank for the included engine. A custom trusted directory must contain both ffmpeg.exe and ffprobe.exe. |

Use the application menu **Settings → Documentation** for the complete offline guide. No setup step changes the Unity version in a project.
