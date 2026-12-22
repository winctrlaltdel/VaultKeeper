# VaultKeeper v1.3 — December 21, 2026

Train VaultKeeper to sign in to desktop apps on Windows, with a one-click sign-in offer.

| File | What it is |
|---|---|
| `VaultKeeper-Setup-v1.3.exe` | Windows 10 (1809+) / 11 x64 installer. Installs for your Windows account (no admin needed) and includes the .NET runtime. Installs over earlier versions and keeps your vault. |
| `VaultKeeper-v1.3-linux-x64.tar.gz` | VaultKeeper for Linux (x64), with the .NET runtime included. Unpack it and run `bash install.sh`. See docs/LINUX.md. |
| `VaultKeeper-Firefox-1.3.0.xpi` | The Firefox add-on 1.3.0, signed by Mozilla (unchanged since v1.0). Works with Windows and Linux. |
| `VaultKeeper-ChromeEdge-1.3.0.zip` | The Chrome and Edge add-on for **Load unpacked** (unchanged since v1.0). Also in the Chrome Web Store. |
| `SHA256SUMS.txt` | Checksums to verify the downloads. Attach it to the GitHub release too: Check for updates uses it to verify the installer. |

The installer isn't code-signed yet, so Windows SmartScreen shows "Windows protected your PC": choose **More info → Run anyway**.

See [CHANGELOG.md](../../CHANGELOG.md) for the full history.

**Full Changelog**: https://github.com/winctrlaltdel/VaultKeeper/compare/v1.2...v1.3
