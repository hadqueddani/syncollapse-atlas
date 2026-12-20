# Engineering decisions

## 2026-12-20 · Runtime and repository

A dedicated Git repository at SYNCOLLAPSE Atlas isolates this product from sibling Unity projects. The system SDK is 9.0.203. A verified, repository-local Windows SDK 10.0.405 avoids global changes. Use the [supported .NET 10 LTS release](https://dotnet.microsoft.com/en-us/platform/support/policy) and [Avalonia open-source components](https://avaloniaui.net/platforms) only. Target the [Windows x64 matrix](https://docs.avaloniaui.net/docs/supported-platforms). Avoid commercial-only controls. Pin and audit NuGet packages and collect their notices from the actual release dependency graph.

## 2026-12-20 · Data and safety

Use SQLite in WAL mode for atomic snapshots and concurrent read access. Keep the current file inventory and historical summary data. A file must be hashed for a content equality claim. A name match or graph visibility cannot prove that an asset is unused. Prefer reversible catalog archiving and a recoverable file quarantine. Use a versioned file exchange for editor integration with no socket, code execution or background polling. Choose SHA-256 streaming verification and manifests for backups. Test against isolated fixtures.
