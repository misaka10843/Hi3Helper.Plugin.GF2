# Repository guidance

## Architecture

- Target Girls' Frontline 2: Exilium, China official server.
- Follow the official launcher for game protocol and file formats; follow Hi3Helper.Plugin.Hypergryph for Collapse integration, structure, progress, verification, and release conventions.
- Keep protocol and installation code in Hi3Helper.GF2.Core; keep host adapters in Hi3Helper.Plugin.GF2/Management and helpers in Utils.
- Keep the upstream Hi3Helper.Plugin.Core submodule pinned and unchanged.
- Use Windows PowerShell and the SDK specified by global.json.
- Add comments only for necessary protocol or interoperability constraints. Keep English and Chinese READMEs consistent.

## Installation

- Preserve all five resource version components independently of Core's four-component display version.
- Validate paths, archive entries, lengths, and checksums. Reject traversal, links, and reparse points. Multipart ETags are not MD5 hashes.
- Preserve unknown configuration keys and reusable partial downloads. Do not delete arbitrary game files.
- Use exclusive operation locks. Commit version metadata only after complete verification and a bounded repair pass.
- Keep size queries inexpensive. Report verification through callbacks, maintain a continuous download phase, and throttle progress callbacks around 300 ms.
- Do not implement unverified endpoints, settings, preload, authentication, or anti-cheat modifications.
- Keep original binaries, decompiled vendor code, captures, and large data under ignored analysis/.

## Validation and releases

- Build Release x64 and Native AOT. Run ProtocolTests, PresentationTests, AbiSmoke, Test-PluginRelease.ps1, and actionlint when relevant.
- Keep CI offline. Live tests use public metadata and small samples, not a complete game download.
- Use Build-Plugin.ps1 and the SHA-256-pinned Indexer. Separate symbols and validate the manifest and Brotli archive.
- Build releases at the dispatch SHA. Never replace existing tags or assets. Stable distribution uses a GF2/ release-repository PR; skip version writeback on advanced branches.
- Use English conventional commits: `feat (module): description` or `fix (module): description`. Commit or push only when requested.
- Do not replace a loaded plugin or interrupt an active download. Back up the deployed DLL and manifest before replacement.
