## VaultKeeper v1.0

VaultKeeper 1.0 is the first release that isn't a beta. It brings together everything from the b1.x betas: an
encrypted vault on your PC, folders, templates, custom fields and attachments, Windows Hello and badge + fingerprint
unlock, key file or YubiKey, a recovery key, cloud sync, shared folders, backups, import and export, password health
with a breach check, 2FA codes, auto-type, SSH agent support, and auto-login, 2FA fill and passkeys in Firefox,
Chrome and Edge.

### New since b1.7
- **Chrome Web Store.** The Chrome and Edge add-on can be installed from the Chrome Web Store (Edge can use it too).
  ⋯ → **Chrome and Edge auto-login…** has the link. The unpacked copy still works.
- **Firefox add-on 1.3.0 is signed by Mozilla**, so 2FA fill and passkeys work in regular Firefox.
- **Error reports.** If something goes wrong, VaultKeeper keeps running where it can, saves a log and offers to open
  a problem report. If it closed unexpectedly, it tells you on the next start. Logs never contain vault contents.
  Help → **Open error logs folder** shows them.
- **User guide**: Help → **User guide** opens [docs/USER_GUIDE.md](https://github.com/winctrlaltdel/VaultKeeper/blob/main/docs/USER_GUIDE.md).

### Security
- A security review of the whole app. The printable recovery sheet is now deleted from the Temp folder a few
  minutes after it opens (and on the next start, if VaultKeeper closed first).
- [SECURITY.md](https://github.com/winctrlaltdel/VaultKeeper/blob/main/SECURITY.md) explains how your data is protected, what VaultKeeper can't protect against, and how to
  report a problem privately. [PRIVACY.md](https://github.com/winctrlaltdel/VaultKeeper/blob/main/PRIVACY.md) lists what ever leaves your PC.
- Ready for code signing: a GitHub Actions build that signs with SignPath once the project is accepted
  (see [docs/CODE_SIGNING.md](https://github.com/winctrlaltdel/VaultKeeper/blob/main/docs/CODE_SIGNING.md)). This release is still unsigned.

### Fixes
- Logins saved from Chrome or Edge were labelled "Saved from Firefox".
- The browser pairing prompt only mentioned Firefox.

### Updating from a beta
Check for updates in the b1.x betas doesn't recognise "v1.0" as newer, so install it once with the installer below.
It installs over the beta and keeps your vault. From v1.0 on, Check for updates works as before.

### Downloads
- `VaultKeeper-Setup-v1.0.exe`: Windows installer. It installs over earlier versions, and your vault data isn't touched.
- `VaultKeeper-Firefox-1.3.0.xpi`: the Firefox add-on, signed by Mozilla.
- `VaultKeeper-ChromeEdge-1.3.0.zip`: the Chrome and Edge add-on for Load unpacked (or install it from the Chrome Web Store).

**Full Changelog**: https://github.com/winctrlaltdel/VaultKeeper/compare/b1.7...v1.0

[Code signing policy](https://github.com/winctrlaltdel/VaultKeeper/blob/main/CODE_SIGNING_POLICY.md): free code signing provided by SignPath.io, certificate by SignPath Foundation (applied for; this release is not signed yet).
