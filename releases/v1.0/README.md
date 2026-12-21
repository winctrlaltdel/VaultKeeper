# VaultKeeper v1.0 — December 21, 2026

The first full release: everything from the b1.x betas, plus error reports, a user guide, a security review and the Chrome Web Store add-on.

| File | What it is |
|---|---|
| `VaultKeeper-Setup-v1.0.exe` | Windows 10 (1809+) / 11 x64 installer. Installs for your Windows account (no admin needed), adds Start menu and optional desktop shortcuts, and an uninstall entry in Settings → Apps. Includes the .NET runtime. Installs over earlier versions and keeps your vault. |
| `VaultKeeper-Firefox-1.3.0.xpi` | The Firefox auto-login add-on 1.3.0, signed by Mozilla: logins, 2FA code fill and passkeys. Open it in Firefox to install it permanently; it replaces earlier versions. |
| `VaultKeeper-ChromeEdge-1.3.0.zip` | The Chrome and Edge add-on for **Load unpacked**. You can also install it from the Chrome Web Store (link in VaultKeeper under ⋯ → Chrome and Edge auto-login). |
| `SHA256SUMS.txt` | Checksums to verify the downloads. Attach it to the GitHub release too: Check for updates uses it to verify the installer. |

The installer isn't code-signed yet, so Windows SmartScreen shows "Windows protected your PC": choose **More info → Run anyway**.

See [CHANGELOG.md](../../CHANGELOG.md) for the full history.

**Full Changelog**: https://github.com/winctrlaltdel/VaultKeeper/compare/b1.7...v1.0
