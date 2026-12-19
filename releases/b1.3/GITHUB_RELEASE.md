## VaultKeeper b1.3 (beta)

### New
- **Help menu** in the top bar: *About VaultKeeper*, *Check for updates…*, *Release notes*, *VaultKeeper on GitHub* and *Report a problem*.
- **About VaultKeeper** shows the version, that VaultKeeper is written in C# with WinUI 3 (Windows App SDK), the .NET and Windows versions, and where your vault is stored.
- **Check for updates** finds newer releases here on GitHub (betas included) and shows their release notes. Click *Download and install* and it downloads the installer, verifies it against `SHA256SUMS.txt`, installs it quietly and reopens VaultKeeper. Your vault isn't touched.

### Downloads
- **VaultKeeper-Setup-b1.3.exe**: Windows 10 (1809+) / 11 x64 installer. Per-user, no admin needed, and installs over earlier versions without touching your vault. It isn't code-signed yet, so on the SmartScreen warning choose *More info → Run anyway*.
- **VaultKeeper-Firefox-1.1.0.xpi**: the Firefox auto-login add-on, signed by Mozilla (unchanged).
- **SHA256SUMS.txt**: checksums (used by Check for updates).

**Full Changelog**: https://github.com/winctrlaltdel/VaultKeeper/commits/b1.3
