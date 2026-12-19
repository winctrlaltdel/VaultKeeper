## VaultKeeper b1.4 (beta)

First of the betas on the way to v1.0.

### New
- **Import** from ⋯ → **Import**:
  - KeePass and KeePassXC databases (`.kdbx`), with password and/or key file. Groups become folders; custom fields, attachments, tags, expiry dates and old passwords come across.
  - CSV exports from Bitwarden, 1Password, LastPass, Chrome, Edge, Firefox and KeePassXC. VaultKeeper recognises the columns by name, so most other CSVs work too.
  - Bitwarden JSON exports, including cards, identities, hidden fields and password history.
  - Entries you already have (same title, username, website and password) are skipped. You can put everything in a new folder.
- **Export** from ⋯ → **Export**: to an encrypted KeePass database (KDBX 4 with Argon2id, password and optional key file), or to an unencrypted CSV after a clear warning. Exported CSV cells can't run as spreadsheet formulas.
- **Encrypted backups** (⋯ → **Backups…**). Set a backup passphrase once, then:
  - **Back up now** saves a `.vkbackup` file anywhere, such as a USB drive or another cloud folder.
  - **Automatic backups** are written when VaultKeeper locks or closes, only if something changed. VaultKeeper keeps the newest 5–50 in the folder you choose.
  - **Restore** adds back entries that are missing from your vault. It never overwrites or removes anything.
  - Backups open on any PC with the passphrase, unlike `vault.db`, which only opens under your Windows account.
- **Subfolders.** Right-click a folder for **New subfolder** and **Move folder to**, or drag a folder onto another one (or onto *No folder* for the top level). A folder shows the entries of its subfolders too. Deleting a folder moves its subfolders up one level.
- **Entry templates.** The arrow next to **New entry** offers Login, Credit card, Wi-Fi network, Software license, Secure note and SSH key, each with the right icon and fields.
- **Custom fields** on any entry, such as PINs, security answers or account numbers. Mark a field as hidden to mask it and clear it from the clipboard like a password.
- **Attachments**: up to 5 MB per file and 10 MB per entry, encrypted with the entry. Use **Save as…** to get one back.
- **Password history.** Old passwords are now kept, encrypted, newest first (up to 20). You can see and copy them from the **Log**.
- **Recycle bin.** Deleted entries go to the recycle bin first. You can restore them, empty the bin, or have VaultKeeper delete them for good after 7, 30 or 90 days.
- **Password generator** with random passwords (8–64 characters, choice of character sets, no look-alike characters) and passphrases from the EFF word list (3–10 words, separator, capitals, number). It shows an estimated strength.
- **Settings** (⋯ → **Settings…**): auto-lock time (or never), lock when Windows locks or the PC sleeps, how long copied passwords stay on the clipboard, and recycle bin clean-up.

### Security
- **Argon2id** now protects your PIN or password (64 MiB, 3 passes), which makes guessing much slower on graphics cards. Existing vaults switch over the next time you unlock. Backup passphrases use Argon2id too.

### Other
- VaultKeeper is now licensed under the **GNU GPL v3** so it can use KeePassLib (GPL) for KeePass files.
- Self-tests for import and export, the folder tree and the generator run with every build (`tests\VaultKeeper.Tests`).

### Downloads
- `VaultKeeper-Setup-b1.4.exe`: Windows installer. It installs over earlier versions, and your vault data isn't touched.
- `VaultKeeper-Firefox-1.1.0.xpi`: the Firefox add-on, signed by Mozilla. It's unchanged since b1.1.

**Full Changelog**: https://github.com/winctrlaltdel/VaultKeeper/commits/b1.4

