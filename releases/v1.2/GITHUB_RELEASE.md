## VaultKeeper v1.2: select several entries

### New
- **Select several entries at once**, on Windows and Linux. Ctrl-click adds or removes an entry, Shift-click selects
  a range.
- Drag the selection onto a folder, "No folder" or the recycle bin in the sidebar, or use **Move to folder** and
  **Move to recycle bin** in the detail pane or the right-click menu.
- In the recycle bin, restore or delete several entries together.

### Fixes
- Cloud sync and shared folders work on network folders opened through KDE's Dolphin (kio-fuse), which failed with
  "Inappropriate ioctl for device".

### Install
- Windows: run `VaultKeeper-Setup-v1.2.exe`. It installs over earlier versions and keeps your vault.
- Linux: `tar xzf VaultKeeper-v1.2-linux-x64.tar.gz`, `cd VaultKeeper-v1.2-linux-x64`, `bash install.sh`.
  On Arch you can also run `makepkg -si` in `packaging/arch`.

### Downloads
- `VaultKeeper-Setup-v1.2.exe`: Windows installer.
- `VaultKeeper-v1.2-linux-x64.tar.gz`: Linux (x64), .NET runtime included.
- `VaultKeeper-Firefox-1.3.0.xpi`: the Firefox add-on, signed by Mozilla.
- `VaultKeeper-ChromeEdge-1.3.0.zip`: the Chrome and Edge add-on for Load unpacked (or install it from the Chrome Web Store).

**Full Changelog**: https://github.com/winctrlaltdel/VaultKeeper/compare/v1.1...v1.2

[Code signing policy](https://github.com/winctrlaltdel/VaultKeeper/blob/main/CODE_SIGNING_POLICY.md): free code signing provided by SignPath.io, certificate by SignPath Foundation (applied for; this release is not signed yet).
