#!/usr/bin/env bash
#
# Build the TQVaultAE Linux AppImage — one self-contained file the end user
# double-clicks. No .NET on the target, no arguments, no paths: the app finds the
# Steam game itself and writes vaults/settings to ~/.local/share/TQVaultAE.
#
# Usage:   scripts/build-appimage.sh
# Output:  dist/TQVaultAE-x86_64.AppImage
#
# Needs: the .NET 10 SDK (found at /opt/dotnet10 or on PATH), ImageMagick
# (`convert`, for the icon), and FUSE (to run appimagetool). appimagetool itself
# is downloaded to a cache on first run.

set -euo pipefail

# --- locations ---------------------------------------------------------------
# Repo root = parent of this script's directory, so the script works from anywhere.
SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO="$(cd "$SCRIPT_DIR/.." && pwd)"

PROJECT="$REPO/src/TQVaultAE.Avalonia/TQVaultAE.Avalonia.csproj"
ICON_SRC="$REPO/src/TQVaultAE.Avalonia/Assets/Img/Majestic Chest.png"
RID="linux-x64"
ARCH="x86_64"

PUBLISH_DIR="$REPO/build/appimage-publish"
APPDIR="$REPO/build/TQVaultAE.AppDir"
OUT_DIR="$REPO/dist"
OUT="$OUT_DIR/TQVaultAE-$ARCH.AppImage"

CACHE="${XDG_CACHE_HOME:-$HOME/.cache}/tqvaultae-build"
APPIMAGETOOL="$CACHE/appimagetool.AppImage"

# --- locate dotnet -----------------------------------------------------------
if [[ -x /opt/dotnet10/dotnet ]]; then
	export DOTNET_ROOT=/opt/dotnet10
	DOTNET=/opt/dotnet10/dotnet
elif command -v dotnet >/dev/null 2>&1; then
	DOTNET="$(command -v dotnet)"
else
	echo "ERROR: dotnet not found (looked in /opt/dotnet10 and on PATH)." >&2
	exit 1
fi
echo "==> dotnet: $DOTNET"

# --- prerequisites -----------------------------------------------------------
command -v convert >/dev/null 2>&1 || { echo "ERROR: ImageMagick 'convert' not found." >&2; exit 1; }

# appimagetool (downloaded once, cached)
if [[ ! -x "$APPIMAGETOOL" ]]; then
	echo "==> downloading appimagetool (first run only)"
	mkdir -p "$CACHE"
	curl -fsSL -o "$APPIMAGETOOL" \
		"https://github.com/AppImage/appimagetool/releases/download/continuous/appimagetool-x86_64.AppImage"
	chmod +x "$APPIMAGETOOL"
fi

# --- 1. self-contained publish ----------------------------------------------
# self-contained: the .NET runtime ships inside, so the target needs no dotnet.
# NOT single-file: single-file leaves Assembly.Location empty, which breaks DI here.
echo "==> publishing self-contained ($RID)"
rm -rf "$PUBLISH_DIR"
"$DOTNET" publish "$PROJECT" \
	-c Release -r "$RID" --self-contained true \
	-p:PublishSingleFile=false \
	-o "$PUBLISH_DIR" >/dev/null
echo "    published: $(du -sh "$PUBLISH_DIR" | cut -f1)"

# --- 2. assemble the AppDir --------------------------------------------------
echo "==> assembling AppDir"
rm -rf "$APPDIR"
mkdir -p "$APPDIR/usr/bin"
cp -r "$PUBLISH_DIR/." "$APPDIR/usr/bin/"

# icon: square 256x256 PNG (AppImage/desktop standard)
convert "$ICON_SRC" -resize 256x256 -background none -gravity center -extent 256x256 \
	"$APPDIR/tqvaultae.png"
cp "$APPDIR/tqvaultae.png" "$APPDIR/.DirIcon"

# desktop entry (shows in the app menu once installed)
cat > "$APPDIR/tqvaultae.desktop" <<'DESK'
[Desktop Entry]
Type=Application
Name=TQVaultAE (Linux)
Comment=Titan Quest item vault manager — native Linux port
Exec=tqvaultae
Icon=tqvaultae
Categories=Game;Utility;
Terminal=false
DESK

# AppRun: the entry point AppImage calls
cat > "$APPDIR/AppRun" <<'RUN'
#!/bin/bash
HERE="$(dirname "$(readlink -f "${0}")")"
exec "$HERE/usr/bin/TQVaultAE.Avalonia" "$@"
RUN
chmod +x "$APPDIR/AppRun"

# --- 3. pack the AppImage ----------------------------------------------------
echo "==> packing AppImage"
mkdir -p "$OUT_DIR"
rm -f "$OUT"
ARCH="$ARCH" "$APPIMAGETOOL" --no-appstream "$APPDIR" "$OUT" >/dev/null

echo
echo "==> done"
echo "    $OUT"
echo "    $(du -h "$OUT" | cut -f1)"
echo
echo "Give the user that one file. They mark it executable and double-click it —"
echo "no .NET, no paths. It finds the Steam game and writes to ~/.local/share/TQVaultAE."
