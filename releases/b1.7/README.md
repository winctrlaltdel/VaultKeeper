# VaultKeeper b1.7 (beta) — December 21, 2026

Shared folders kept in step through an encrypted share file, and sending entries securely as a one-time encrypted file.

| File | What it is |
|---|---|
| `VaultKeeper-Setup-b1.7.exe` | Windows 10 (1809+) / 11 x64 installer. Installs for your Windows account (no admin needed), adds Start menu and optional desktop shortcuts, and an uninstall entry in Settings → Apps. Includes the .NET runtime. Installs over earlier versions and keeps your vault. |
| `VaultKeeper-Firefox-1.1.0.xpi` | The Firefox auto-login add-on, signed by Mozilla (logins only). Open it in Firefox to install it permanently. |
| `VaultKeeper-Firefox-1.3.0.zip` | The new Firefox add-on with 2FA fill and passkeys, not yet signed. Submit it on addons.mozilla.org to get a signed `.xpi`. |
| `VaultKeeper-ChromeEdge-1.3.0.zip` | The Chrome and Edge add-on. Unzip it and use **Load unpacked** in `chrome://extensions` or `edge://extensions`. The installer also puts it in the `ChromeExtension` folder next to VaultKeeper.exe. |
| `SHA256SUMS.txt` | Checksums to verify the downloads. Attach it to the GitHub release too: Check for updates uses it to verify the installer. |

The installer isn't code-signed yet, so Windows SmartScreen shows "Windows protected your PC": choose **More info → Run anyway**.

See [CHANGELOG.md](../../CHANGELOG.md) for the full history.

**Full Changelog**: https://github.com/winctrlaltdel/VaultKeeper/compare/b1.6...b1.7
