# Changelog

Release history of the **Linux / Avalonia port**. The platform-neutral core is reused from
[TQVaultAE](https://github.com/EtienneLamoureux/TQVaultAE) — see its
[release notes](https://github.com/EtienneLamoureux/TQVaultAE/releases) for the core's own history.

## v1.0.2

- Fixed: worn equipment was not read when the save folder's path did not contain `Titan Quest - Immortal Throne`, and saving the character removed it from the file. Affects v1.0.1 with a Save Folder set. The file from before the write is in the `Backups` folder.
- Fixed: crash at every start when the last opened character could not be read, for example with a wrong game path. The app now opens and shows the error.
- Fixed: character folders that start with two underscores, as on the mobile version, opened empty.
- Fixed: stash files from the mobile version, which carry an extra `unlockedInventory` value, did not open. The value is now read and kept on save. The mobile version is not officially supported, and a stash saved by the app has not been tested on the phone.
- Known: a changed game path takes effect only after a restart, which the app offers.

## v1.0.1

- Fixed: characters were not found when the game is on a second Steam library. All libraries declared in `libraryfolders.vdf` are now searched for saves.
- Added: Save Folder setting (Configure → Save Folder), for when the automatic search misses the saves.

## v1.0.0

First native Linux release (Avalonia UI).

- Full item vault: two boards side by side, real game icons, drag & drop, stat tooltips.
- Reads and writes `.chr` / `.bst` with the correct checksum; a timestamped backup is made before every write.
- Item forge, character editor, tags, and advanced search — ported from the original.
- Self-contained AppImage — no .NET, no Wine/Proton.
