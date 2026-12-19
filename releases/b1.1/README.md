# VaultKeeper b1.1 (beta) — December 18, 2026

> **Use [b1.2](../b1.2/) instead.** The b1.1 installer's app closes right after starting (its build was missing `VaultKeeper.pri`). b1.2 fixes that, and has no other changes.

| File | What it is |
|---|---|
| `VaultKeeper-Setup-b1.1.exe` | Windows 10 (1809+) / 11 x64 installer. Installs for your Windows account (no admin needed), adds Start menu and optional desktop shortcuts, and an uninstall entry in Settings → Apps. Includes the .NET runtime. |
| `86aab14befc8458db2e7-1.1.0.xpi` | The Firefox auto-login add-on, signed by Mozilla. Open it in Firefox (or drag it onto a Firefox window) to install it permanently. |
| `VaultKeeper-Firefox-1.1.0.zip` | The same add-on, unsigned (the package that was submitted to Mozilla). |
| `SHA256SUMS.txt` | Checksums to verify the downloads. |

The installer isn't code-signed yet, so Windows SmartScreen shows "Windows protected your PC": choose **More info → Run anyway**.

Uninstalling keeps your vault (`%LOCALAPPDATA%\VaultKeeper`). See the main README for the full b1.1 patch notes.

See [CHANGELOG.md](../../CHANGELOG.md) for everything new in b1.1.

**Full Changelog**: https://github.com/winctrlaltdel/VaultKeeper/commits/b1.1
