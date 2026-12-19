# VaultKeeper b1.2 (beta) — December 18, 2026

Fixes the b1.1 installer: the installed app closed right after starting, because the build was missing `VaultKeeper.pri`. There are no other changes from b1.1.

| File | What it is |
|---|---|
| `VaultKeeper-Setup-b1.2.exe` | Windows 10 (1809+) / 11 x64 installer. Installs for your Windows account (no admin needed), adds Start menu and optional desktop shortcuts, and an uninstall entry in Settings → Apps. Includes the .NET runtime. Installs over b1.1 and keeps your vault. |
| `VaultKeeper-Firefox-1.1.0.xpi` | The Firefox auto-login add-on, signed by Mozilla. Open it in Firefox (or drag it onto a Firefox window) to install it permanently. |
| `SHA256SUMS.txt` | Checksums to verify the downloads. |

The installer isn't code-signed yet, so Windows SmartScreen shows "Windows protected your PC": choose **More info → Run anyway**.

See [CHANGELOG.md](../../CHANGELOG.md) for the full history.

**Full Changelog**: https://github.com/winctrlaltdel/VaultKeeper/commits/b1.2
