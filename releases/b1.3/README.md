# VaultKeeper b1.3 (beta) — December 18, 2026

Adds a **Help** menu with **About VaultKeeper** and **Check for updates**, which can download and install new versions from GitHub for you.

| File | What it is |
|---|---|
| `VaultKeeper-Setup-b1.3.exe` | Windows 10 (1809+) / 11 x64 installer. Installs for your Windows account (no admin needed), adds Start menu and optional desktop shortcuts, and an uninstall entry in Settings → Apps. Includes the .NET runtime. Installs over earlier versions and keeps your vault. |
| `VaultKeeper-Firefox-1.1.0.xpi` | The Firefox auto-login add-on, signed by Mozilla (unchanged since b1.1). Open it in Firefox to install it permanently. |
| `SHA256SUMS.txt` | Checksums to verify the downloads. Attach it to the GitHub release too: Check for updates uses it to verify the installer. |

The installer isn't code-signed yet, so Windows SmartScreen shows "Windows protected your PC": choose **More info → Run anyway**.

See [CHANGELOG.md](../../CHANGELOG.md) for the full history.

**Full Changelog**: https://github.com/winctrlaltdel/VaultKeeper/commits/b1.3
