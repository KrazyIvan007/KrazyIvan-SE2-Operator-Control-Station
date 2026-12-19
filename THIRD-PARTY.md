# Third-party components

- **SE2Core.** The two plugin projects vendor the PrototypeEngineers support code. The upstream MIT notice is in `THIRD-PARTY/SE2Core-MIT.txt`. Upstream: https://github.com/KeenSoftwareHouse/Se2PrototypeHubandSkill
- **Harmony.** The plugin projects reference Lib.Harmony 2.3.6 via NuGet. Preserve `THIRD-PARTY/Harmony-MIT.txt` if distributing a binary that contains Harmony. Upstream: https://github.com/pardeike/Harmony
- **Space Engineers 2 and its SharpDX assemblies.** The build reads references from the installed Steam game. This folder contains no game DLLs or decompiled reference files. Verify terms separately before distributing any external binary.
- **Tracking software.** Native tracking uses the applicable vendor runtime at run time. OpenTrack and TrackIR are separate from this source folder.

- **Home music.** See [MusicCredits.txt](VkbHosasControl/Assets/MusicCredits.txt) for the CC0 recordings and artist links.
- **Artwork.** See [Asset inventory](ASSET-INVENTORY.md) for placeholder resources. Documentation screenshots show the release UI.
- **Build tools.** The .NET SDK, Inno Setup, Python and ReportLab are external tools. Keep the runtime notices with binary distributions.
