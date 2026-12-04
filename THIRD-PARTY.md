# Third-party components

- **SE2Core.** The two plugin projects vendor the PrototypeEngineers support code. The upstream MIT notice is in `THIRD-PARTY/SE2Core-MIT.txt`. Upstream: https://github.com/KeenSoftwareHouse/Se2PrototypeHubandSkill
- **Harmony.** The plugin projects reference Lib.Harmony 2.3.6 via NuGet. Preserve `THIRD-PARTY/Harmony-MIT.txt` if distributing a binary that contains Harmony. Upstream: https://github.com/pardeike/Harmony
- **Space Engineers 2 and its SharpDX assemblies.** The build reads references from the installed Steam game. This folder contains no game DLLs or decompiled reference files. Verify terms separately before distributing any external binary.
- **Tracking software.** Native tracking uses the applicable vendor runtime at run time. OpenTrack and TrackIR are separate from this source folder.
- **Artwork.** Manufacturer photos, the operator logo, and the existing launch art and app icon are absent from this review. Placeholder resources are listed in `ASSET-INVENTORY.md`. The placeholder manual can be regenerated from source.
- **Installer and build tools.** Inno Setup, the .NET SDK and runtime, Python, and ReportLab are external tools or dependencies. Retain applicable notices if you bundle any of them with a distribution.
