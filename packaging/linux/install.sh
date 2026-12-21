#!/usr/bin/env bash
# Installs VaultKeeper for Linux for the current user only (no root needed). Run it from the release download
# (VaultKeeper-v*-linux-*.tar.gz: installs the ready-made app) or from a checkout of the repository (builds it first):
#   app        ~/.local/lib/vaultkeeper
#   command    ~/.local/bin/vaultkeeper
#   menu entry ~/.local/share/applications/vaultkeeper.desktop
# Building from a checkout needs the .NET 10 SDK (Arch: sudo pacman -S dotnet-sdk-10.0). The release download needs
# nothing extra.
#
#   ./install.sh                             from the release download: install the included app
#   packaging/linux/install.sh               from a checkout: build and install (self-contained unless --framework)
#   packaging/linux/install.sh --framework   use the system's .NET runtime instead of bundling one
#   packaging/linux/install.sh --uninstall   remove the app (your vault in ~/.local/share/VaultKeeper is kept)
set -euo pipefail

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
data="${XDG_DATA_HOME:-$HOME/.local/share}"
app="$HOME/.local/lib/vaultkeeper"
bin="$HOME/.local/bin"

if [[ "${1:-}" == "--uninstall" ]]; then
  rm -rf "$app"
  rm -f "$bin/vaultkeeper" "$data/applications/vaultkeeper.desktop" \
        "$data/icons/hicolor/128x128/apps/vaultkeeper.png" "$data/icons/hicolor/512x512/apps/vaultkeeper.png"
  echo "VaultKeeper removed. Your vault and settings are still in ~/.local/share/VaultKeeper and ~/.config/VaultKeeper."
  exit 0
fi

if [[ -f "$here/app/vaultkeeper" ]]; then
  # Release download: app/ holds the ready-made app (browser add-ons included), the rest sits next to this script.
  out="$here/app"
  desktop="$here/vaultkeeper.desktop"
  icons="$here"
else
  # Checkout: build the app first.
  repo="$(cd "$here/../.." && pwd)"
  command -v dotnet >/dev/null || { echo "The .NET 10 SDK is needed. On Arch: sudo pacman -S dotnet-sdk-10.0" >&2; exit 1; }
  case "$(uname -m)" in
    aarch64|arm64) rid=linux-arm64 ;;
    *) rid=linux-x64 ;;
  esac
  self_contained=true
  [[ "${1:-}" == "--framework" ]] && self_contained=false

  export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
  out="$(mktemp -d)"
  trap 'rm -rf "$out"' EXIT
  echo "Building VaultKeeper ($rid)..."
  dotnet publish "$repo/Linux/VaultKeeper.Linux.csproj" -c Release -r "$rid" --self-contained "$self_contained" \
    -p:DebugType=none -o "$out" --nologo -v quiet
  desktop="$repo/packaging/linux/vaultkeeper.desktop"
  icons="$repo/Assets"
fi

rm -rf "$app"
mkdir -p "$app" "$bin" "$data/applications"
cp -a "$out/." "$app/"
# Files packed on Windows lose their "executable" mark.
chmod +x "$app/vaultkeeper"
[[ -f "$app/createdump" ]] && chmod +x "$app/createdump"
ln -sf "$app/vaultkeeper" "$bin/vaultkeeper"
sed "s#^Exec=vaultkeeper#Exec=$app/vaultkeeper#" "$desktop" > "$data/applications/vaultkeeper.desktop"
install -Dm644 "$icons/icon-128.png" "$data/icons/hicolor/128x128/apps/vaultkeeper.png"
install -Dm644 "$icons/icon-512.png" "$data/icons/hicolor/512x512/apps/vaultkeeper.png"
command -v update-desktop-database >/dev/null && update-desktop-database -q "$data/applications" || true

echo "VaultKeeper is installed. Start it from your app menu, or run: vaultkeeper"
case ":$PATH:" in *":$bin:"*) ;; *) echo "(Add $bin to your PATH to run it by name.)" ;; esac
