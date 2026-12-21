## VaultKeeper b1.7 (beta)

Fourth of the betas on the way to v1.0.

### New
- **Shared folders.** Right-click a folder → **Share folder…** to keep it in an encrypted share file. Put the file in a folder other people can reach, such as a shared OneDrive, Dropbox or Google Drive folder, or a network drive, and give them the share password (VaultKeeper makes a strong one for you).
  - They choose ⋯ → **Join a shared folder…**, pick the file and enter the password. The folder appears in their vault and stays in step while VaultKeeper is unlocked: after each change, and within 30 seconds of someone else's.
  - **Two-way** lets everyone add, change and delete. **Send only** gives others a copy that only you change. **Receive only** (when joining) keeps your copy matching the file.
  - If two people change the same entry, the newer change wins. An edit beats a deletion, and deleted entries go to the recycle bin, not away for good.
  - Shared folders show a people icon. Right-click → **Shared folder settings…** shows when it last synced, any problem, the share password, and **Stop sharing**.
- **Send securely.** Right-click an entry → **Send securely…** saves it to an encrypted `.vkshare` file you can email or put on a USB stick, with a password to send separately. The other person uses ⋯ → **Import** → **VaultKeeper share file**.

### Security
- Share files use Argon2id and AES-256-GCM, like backups. Only the current password is shared: old passwords and the entry log stay in your vault.
- Share passwords are kept inside your encrypted vault.

### Fixes
- The Chrome and Edge add-on folder now includes its icon. Without it, Load unpacked failed.

### Downloads
- `VaultKeeper-Setup-b1.7.exe`: Windows installer. It installs over earlier versions, and your vault data isn't touched.
- `VaultKeeper-Firefox-1.1.0.xpi`: the signed Firefox add-on from b1.1 (logins only), until 1.3.0 is signed.
- `VaultKeeper-Firefox-1.3.0.zip`: Firefox add-on with 2FA fill and passkeys, for signing on addons.mozilla.org.
- `VaultKeeper-ChromeEdge-1.3.0.zip`: Chrome and Edge add-on for Load unpacked (also installed next to VaultKeeper.exe).

**Full Changelog**: https://github.com/winctrlaltdel/VaultKeeper/compare/b1.6...b1.7
