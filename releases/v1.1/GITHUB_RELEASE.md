## VaultKeeper v1.1: now on Linux

### New
- **VaultKeeper for Linux.** A native Linux app for Arch and other distributions, with the same vault, cloud sync,
  shared folders, backups, import and export, 2FA codes, password health, SSH agent, YubiKey and browser auto-login
  as on Windows. Vaults synced from Windows open on Linux and the other way round.
- On Linux the computer's key lives in GNOME Keyring or KWallet (or a private file without one), browser fills ask
  for an OK in VaultKeeper's window, and copied passwords are kept out of KDE's clipboard history.
- Setup and differences from Windows: [docs/LINUX.md](https://github.com/winctrlaltdel/VaultKeeper/blob/main/docs/LINUX.md).

### Fixes
- Left-clicking a folder in the sidebar didn't show its entries (right-click did). You can still drag folders.
- An error log ("Pipe is broken") could appear after using the browser add-on.

### Install on Linux
```sh
tar xzf VaultKeeper-v1.1-linux-x64.tar.gz
cd VaultKeeper-v1.1-linux-x64
bash install.sh
```
On Arch you can also build the package: `makepkg -si` in `packaging/arch` of the source.

### Downloads
- `VaultKeeper-Setup-v1.1.exe`: Windows installer. It installs over earlier versions, and your vault data isn't touched.
- `VaultKeeper-v1.1-linux-x64.tar.gz`: Linux (x64), .NET runtime included.
- `VaultKeeper-Firefox-1.3.0.xpi`: the Firefox add-on, signed by Mozilla.
- `VaultKeeper-ChromeEdge-1.3.0.zip`: the Chrome and Edge add-on for Load unpacked (or install it from the Chrome Web Store).

**Full Changelog**: https://github.com/winctrlaltdel/VaultKeeper/compare/v1.0...v1.1

[Code signing policy](https://github.com/winctrlaltdel/VaultKeeper/blob/main/CODE_SIGNING_POLICY.md): free code signing provided by SignPath.io, certificate by SignPath Foundation (applied for; this release is not signed yet).
