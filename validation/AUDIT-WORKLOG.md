# Release audit · 1.3.0-preview.1

Continuation of [scale, performance and integration checks](SCALE-WORKLOG.md). Local distribution only. No signing, Store registration, GitHub deployment or updates to old builds.

## Desktop regression and scaling

The first integrated run (full-a) passed 387 of 391. Three graph tests assumed a two-scene project would always start on Signal Harbor. With the third scene the project starts on Marker Run. Tests now follow MarkerRun.cs both ways before explicitly opening Signal Harbor and following the original North Light links. The stress fixture had reused the GUIDs of 120 “orphan” materials under a different path in build evidence. This correctly excludes those materials from the new rule. Added 120 controls without evidence and require the original pagination plus both outcomes. All seven focused cases passed in regression-issues, including the real Unity export and native window.

The new 140-image Avalonia matrix exercises each advanced page in EN/dark and ES/light at 1280 × 720, 1366 × 768, 1920 × 1080 and 2560 × 1440 with 100%, 125%, 150% and 200% render scaling where the logical desktop can host 810 × 440. A screen of 1280 × 720 or 1366 × 768 at 200% cannot host the minimum. The initial compact page exceeded its viewport. The next pass left too little space for the model view. Reduced the page minimum only for these workspaces and compacted the controls on short windows. The fourth pass (dpi-fourth) passed the visibility, virtualization, geometry, text and viewport checks. Inspected rendered sheets at the small, intermediate and large sizes. Tests render offscreen with the actual controls, not physical monitor changes.
