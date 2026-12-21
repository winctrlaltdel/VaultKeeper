## VaultKeeper b1.6 (beta)

Third of the betas on the way to v1.0.

### New
- **Auto-type.** Click into a login box in any app and press **Ctrl+Alt+A**. VaultKeeper finds the entry whose title or website matches the window (or lets you pick one), asks for Windows Hello, then types the username, Tab, the password and Enter. Change or turn off the hotkey in **Settings → Auto-type**.
  - A custom field named `Auto-Type` sets the keys to type, KeePass style, for example `{USERNAME}{TAB}{PASSWORD}{TAB}{TOTP}{ENTER}`. `{DELAY 500}`, `{URL}`, `{TITLE}` and keys like `{TAB 2}` work too. A field named `Auto-Type Window` (for example `*Remote Desktop*`) matches window titles.
- **Chrome and Edge add-on** (⋯ → **Chrome and Edge auto-login…**): the same auto-login, save-login and 2FA fill as the Firefox add-on. It isn't in the Chrome Web Store, so you load it once with **Load unpacked** from the folder VaultKeeper shows.
- **Passkeys.** With the add-on installed, sites that offer "sign in with a passkey" can save the passkey in VaultKeeper and sign in with it after Windows Hello. Passkeys are stored the same way KeePassXC stores them. If VaultKeeper isn't running or has no passkey for the site, the browser's own passkey prompt appears as before.
- **SSH agent.** An entry holding an SSH private key (in a field, the notes or an attachment) shows **Add to SSH agent**, **Remove** and **Copy public key**. Keys go into the Windows OpenSSH agent and are removed when the vault locks or VaultKeeper closes. Tag an entry `ssh-agent` to load its key every time you unlock.
- **Firefox add-on 1.3.0** adds passkeys and fixes the add-on's settings checkbox.

### Notes
- Auto-type can't type into apps running as administrator unless VaultKeeper runs as administrator too (a Windows rule).
- SSH keys with a passphrase aren't supported yet. Remove the passphrase with `ssh-keygen -p` before storing the key. The Windows "OpenSSH Authentication Agent" service must be running.

### Downloads
- `VaultKeeper-Setup-b1.6.exe`: Windows installer. It installs over earlier versions, and your vault data isn't touched.
- `VaultKeeper-Firefox-1.1.0.xpi`: the signed Firefox add-on from b1.1 (logins only), until 1.3.0 is signed.
- `VaultKeeper-Firefox-1.3.0.zip`: Firefox add-on with passkeys, for signing on addons.mozilla.org.
- `VaultKeeper-ChromeEdge-1.3.0.zip`: Chrome and Edge add-on (also installed next to VaultKeeper.exe).

**Full Changelog**: https://github.com/winctrlaltdel/VaultKeeper/compare/b1.5...b1.6
