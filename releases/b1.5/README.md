# VaultKeeper b1.5 (beta) — December 21, 2026

Password health report with a breach check, 2FA (TOTP) codes with Firefox fill, a printable emergency recovery key, and key-file or YubiKey unlock.

| File | What it is |
|---|---|
| `VaultKeeper-Setup-b1.5.exe` | Windows 10 (1809+) / 11 x64 installer. Installs for your Windows account (no admin needed), adds Start menu and optional desktop shortcuts, and an uninstall entry in Settings → Apps. Includes the .NET runtime. Installs over earlier versions and keeps your vault. |
| `VaultKeeper-Firefox-1.1.0.xpi` | The Firefox auto-login add-on, signed by Mozilla (logins only). Open it in Firefox to install it permanently. |
| `VaultKeeper-Firefox-1.2.0.zip` | The new add-on with 2FA code fill, not yet signed. Submit it on addons.mozilla.org to get a signed `.xpi`. |
| `SHA256SUMS.txt` | Checksums to verify the downloads. Attach it to the GitHub release too: Check for updates uses it to verify the installer. |

The installer isn't code-signed yet, so Windows SmartScreen shows "Windows protected your PC": choose **More info → Run anyway**.

See [CHANGELOG.md](../../CHANGELOG.md) for the full history.

**Full Changelog**: https://github.com/winctrlaltdel/VaultKeeper/commits/b1.5
