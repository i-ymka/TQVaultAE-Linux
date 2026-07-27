# Changelog

Release history of the **Linux / Avalonia port**. The platform-neutral core is reused from
[TQVaultAE](https://github.com/EtienneLamoureux/TQVaultAE) — see its
[release notes](https://github.com/EtienneLamoureux/TQVaultAE/releases) for the core's own history.

## v1.0.0

First native Linux release (Avalonia UI).

- Full item vault: two boards side by side, real game icons, drag & drop, stat tooltips.
- Reads and writes `.chr` / `.bst` with the correct checksum; a timestamped backup is made before every write.
- Item forge, character editor, tags, and advanced search — ported from the original.
- Self-contained AppImage — no .NET, no Wine/Proton.
