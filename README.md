<div align="center">

# TQVaultAE — Linux

**The Titan Quest item vault, running natively on Linux — no Wine, no Proton**

[![release](https://img.shields.io/github/v/release/i-ymka/TQVaultAE-Linux?style=flat-square&color=6C3AE0)](https://github.com/i-ymka/TQVaultAE-Linux/releases/latest)&nbsp;&nbsp;[![downloads](https://img.shields.io/github/downloads/i-ymka/TQVaultAE-Linux/total?style=flat-square&color=2ECC71)](https://github.com/i-ymka/TQVaultAE-Linux/releases)&nbsp;&nbsp;[![.NET 10](https://img.shields.io/badge/.NET-10-512BD4?style=flat-square)](#)&nbsp;&nbsp;[![Avalonia](https://img.shields.io/badge/UI-Avalonia%2012-8B5CF6?style=flat-square)](#)&nbsp;&nbsp;[![license](https://img.shields.io/badge/license-MIT-lightgrey?style=flat-square)](LICENSE)

</div>

---

A native Linux build of [TQVaultAE](https://github.com/EtienneLamoureux/TQVaultAE) — the popular tool for storing and organising your Titan Quest Anniversary Edition items outside the game's tiny stash. The original is Windows/WinForms and doesn't run right on Linux (paths, drag & drop, icons and tooltips all break under Wine/Proton). This fork keeps the original's platform-neutral core and rebuilds the interface in **Avalonia**, so it runs natively.

Based on TQVaultAE **5.0.0**. Changes from 5.1.0 and later are not included yet.

Found a bug? [Open an issue](https://github.com/i-ymka/TQVaultAE-Linux/issues).

## Download

Grab the latest **AppImage** from the [Releases page](https://github.com/i-ymka/TQVaultAE-Linux/releases/latest) — one file, no install, no .NET needed.

```
1. download the .AppImage file
2. mark it executable  (chmod +x, or your file manager's "Allow executing")
3. double-click
```

It finds your Steam/Proton game and saves on its own and writes vaults to `~/.local/share/TQVaultAE`. Close the game before moving items — it works on the save files, not the running game.

> **Heads up:** it reads the game data and rewrites your character/vault files, so
> it always makes a timestamped backup before writing anything. Your saves can't be
> corrupted by a bad write.

## What it does

- **Two boards side by side** — your character's stash and bags on one side, a vault on the other.
- **Item grid** with the real game icons, decoded straight from the game's own resources.
- **Drag & drop** items between cells and between boards, with a green/red preview showing whether the target fits.
- **Tooltips** with the full item name (rarity-coloured) and every stat line, pulled from the item database — same content and colours as the original.
- **Editing** — item forge, character editor, tags, advanced search — all ported from the original.
- **Safe saving** — writes `.chr` / `.bst` with the correct checksum, always backing up first.

## Build from source

Needs the **.NET 10 SDK**.

```bash
dotnet build TQVaultAE.slnx -c Release

# run it against a game install (--seed-demo gives you sample vaults with no save needed)
dotnet run --project src/TQVaultAE.Avalonia -- --app "/path/to/Titan Quest - Anniversary Edition" --seed-demo

# package the one-file AppImage for end users
scripts/build-appimage.sh          # -> dist/TQVaultAE-x86_64.AppImage
```

GUI runtime deps (Debian/Ubuntu/Mint): `libx11-6 libice6 libsm6 libfontconfig1 libgl1 libegl1 libglib2.0-0 libglx-mesa0`.

## Credits & license

**TQVaultAE** is by Brandon Wallace, Jesse Calhoun and contributors — the whole platform-neutral core (save parsing, item database, stats, item logic) is theirs and stays under their names. The **Linux / Avalonia port** is by **[ymka](https://iymka.com/)**, and [here is how it went](https://iymka.com/software/tqvault-linux/). Everything is MIT — see [LICENSE](LICENSE).
