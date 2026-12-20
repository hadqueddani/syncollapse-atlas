# Unity and media integration lab

The examples below run only on a developer computer with an independently installed, licensed editor and Unity CLI. The desktop app has no CLI, Hub or editor dependency for its local features. The lab used Unity CLI 1.4.0 and editor 6000.3.8f1. Each invocation uses a new directory under `artifacts/UnityLab`. Use a fresh label on every run.

## Verify original content

```powershell
.\scripts\VerifySample.ps1 -Label SampleCheck01
.\scripts\VerifyCompanion.ps1 -Label ShippingCompanion
.\scripts\VerifyCompanion.ps1 -Label LinkedCheck01 -Linked
```

- **Sample alone** copies the sample and adds a lab-only editor assertion. The editor loaded the lighthouse scene, counted 190 renderers and reported zero missing scripts. The shipping project omits this lab code.
- **Embedded companion** copies the editor assembly into a disposable project's Packages folder and executes the editor batch entry point. See [embedded results](companion.json).
- **External package** tests a [local UPM file reference](https://docs.unity3d.com/6000.3/Documentation/Manual/upm-localpath.html). The test changes only the copied lab project's manifest. It checks the lockfile source, editor version, exported rows and expected scene, prefab and script relationships. The [linked results](companion-local.json) came from an extracted portable package. This exercises package resolution without operating the Package Manager window.

Use `-DeployedExtras` with `VerifyCompanion.ps1` to read the two inputs from the shipped Extras directory. The script compares their file lists and source contents to the trusted checkout, permitting text line-ending differences. It then copies them to the new lab. Never supply untrusted code or a production Unity project. The [exchange protocol](../docs/COMPANION.md) describes supported metadata, limits, stale evidence and interactive cancellation.

## Use real optional integrations in the .NET tests

```powershell
. .\scripts\Environment.ps1
$env:ATLAS_COMPANION_LAB = (Resolve-Path 'artifacts\UnityLab\LinkedCheck01').Path
$env:ATLAS_TEST_FFMPEG = (Resolve-Path 'vendor\MediaKit\ffmpeg.exe').Path
Invoke-AtlasDotnet test tests/Atlas.Tests -c Release --no-restore
```

Use the pinned build from the repository. The test generates a WAV, a short FFV1 video and two derivative files. It checks the Ogg and WebM output containers. It never invokes an editor on a user's project. The FFmpeg test does not establish subjective quality, all codec combinations or speaker output.

## Recreating the scene

`scripts/UnityLab.ps1` and `tools/UnityLab` contain the isolated scene-generation and refinement utilities. They are separate from the editor companion and never run at application startup. Preserve the serializations and sidecars under `samples/Signal Harbor` when preparing a release. The original sample's two matching textures have intentionally different identifiers.

## Development references

The editor setup followed the installed Unity workspace skills. The consulted files were `unity-cli/SKILL.md`, `unity-cli/references/common-workflows.md`, `unity-cli/references/build-run-test.md`, `unity-cli/references/projects-templates.md`, `unity-cli/references/editors-install.md`, `unity-cli/references/integration-advanced.md`, `unity-package-management/SKILL.md`, `new-unity-project/SKILL.md`, `new-unity-project/references/join-and-terms.md`, `new-unity-project/references/packages-and-identity.md`, `new-unity-project/references/checklist.md` and `new-unity-project/references/common-mistakes.md`. None is a runtime dependency.
