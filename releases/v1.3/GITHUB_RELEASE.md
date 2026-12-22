## VaultKeeper v1.3: sign in to desktop apps

### New (Windows)
- **Training** (More options → Training…): teach VaultKeeper the sign-in screens of programs on your PC, such as
  UniFi OS Server. Pick the app's window, the login and what to type (for example just the password and Enter when
  the app already shows the username), press **Test now**, and save. The training is kept on the entry, so it syncs
  to your other PCs.
- **Sign-in offers**: when an app whose window matches a login comes to the front, a small notice in the corner
  offers to sign in. Press **Sign in**, confirm with your fingerprint and VaultKeeper types the login. **Not now**
  hides it for that window, **Never for this app** stops it for that program (undo it in Training), and Settings has
  a switch to turn the offers off. Browsers are left to the browser extensions.
- The auto-type hotkey (Ctrl+Alt+A) uses what you trained too.

### Install
- Windows: run `VaultKeeper-Setup-v1.3.exe`. It installs over earlier versions and keeps your vault.
- Linux: `tar xzf VaultKeeper-v1.3-linux-x64.tar.gz`, `cd VaultKeeper-v1.3-linux-x64`, `bash install.sh`.
  On Arch you can also run `makepkg -si` in `packaging/arch`. (No Linux changes in this release.)

### Downloads
- `VaultKeeper-Setup-v1.3.exe`: Windows installer.
- `VaultKeeper-v1.3-linux-x64.tar.gz`: Linux (x64), .NET runtime included.
- `VaultKeeper-Firefox-1.3.0.xpi`: the Firefox add-on, signed by Mozilla.
- `VaultKeeper-ChromeEdge-1.3.0.zip`: the Chrome and Edge add-on for Load unpacked (or install it from the Chrome Web Store).
- `SHA256SUMS.txt`: attach it too, Check for updates uses it to verify the installer.

**Full Changelog**: https://github.com/winctrlaltdel/VaultKeeper/compare/v1.2...v1.3

[Code signing policy](https://github.com/winctrlaltdel/VaultKeeper/blob/main/CODE_SIGNING_POLICY.md): free code signing provided by SignPath.io, certificate by SignPath Foundation (applied for; this release is not signed yet).
