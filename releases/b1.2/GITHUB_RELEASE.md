## VaultKeeper b1.2 (beta)

Fixes the b1.1 installer, whose app closed right after starting. Please install this one instead.

### Fixed
- **The installed app closed right after starting.** The b1.1 release build was missing `VaultKeeper.pri`, the file holding the app's compiled screens. The release build now always includes it.
- **Release builds are checked before packaging.** The release script stops if that file is missing, and launches the build to make sure it starts and stays open.

### Downloads
- **VaultKeeper-Setup-b1.2.exe**: Windows 10 (1809+) / 11 x64 installer. Per-user, no admin needed, and installs over b1.1 without touching your vault. It isn't code-signed yet, so on the SmartScreen warning choose *More info → Run anyway*.
- **VaultKeeper-Firefox-1.1.0.xpi**: the Firefox auto-login add-on, signed by Mozilla. Open it in Firefox to install.

New in this beta series (from b1.1): cloud sync (Google Drive, OneDrive, Dropbox, iCloud Drive, Box), badge + fingerprint unlock for KSI keyboards, Firefox auto-login and saving logins from Firefox, and drag and drop into folders. See CHANGELOG.md for details.

**Full Changelog**: https://github.com/winctrlaltdel/VaultKeeper/commits/b1.2
