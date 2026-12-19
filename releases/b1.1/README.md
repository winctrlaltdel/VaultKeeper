# VaultKeeper b1.1 (beta) — December 18, 2026

| File | What it is |
|---|---|
| `VaultKeeper-Setup-b1.1.exe` | Windows 10 (1809+) / 11 x64 installer. Installs for your Windows account (no admin needed), adds Start menu and optional desktop shortcuts, and an uninstall entry in Settings → Apps. Includes the .NET runtime. |
| `VaultKeeper-Firefox-1.1.0.zip` | The Firefox auto-login add-on, unsigned. Use the Mozilla-signed `.xpi` once it's available, or load this zip as a temporary add-on from `about:debugging`. |
| `SHA256SUMS.txt` | Checksums to verify the downloads. |

The installer isn't code-signed yet, so Windows SmartScreen shows "Windows protected your PC": choose **More info → Run anyway**.

Uninstalling keeps your vault (`%LOCALAPPDATA%\VaultKeeper`). See the main README for the full b1.1 patch notes.

See [CHANGELOG.md](../../CHANGELOG.md) for everything new in b1.1.

**Full Changelog**: https://github.com/winctrlaltdel/VaultKeeper/commits/b1.1
