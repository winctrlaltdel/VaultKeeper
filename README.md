# VaultKeeper

A local password manager for Windows 11 and Linux, built with C# and SQLite: WinUI 3 on Windows, Avalonia on Linux.

**Current version: v1.3** · [Download](https://github.com/winctrlaltdel/VaultKeeper/releases/latest) · [User guide](docs/USER_GUIDE.md) · [Linux](docs/LINUX.md) · [Security](SECURITY.md) · [Privacy](PRIVACY.md) · [Code signing policy](CODE_SIGNING_POLICY.md)

## Patch notes

### v1.3 — Sign in to desktop apps (December 21, 2026)

Windows: **Training** (More options → Training…) teaches VaultKeeper the sign-in screens of programs on your PC, such
as UniFi OS Server: pick the window, the login and what to type, test it and save. When a trained app's window comes
to the front, a small notice offers to sign in with one click and your fingerprint.

**Full Changelog**: https://github.com/winctrlaltdel/VaultKeeper/compare/v1.2...v1.3

### v1.2 — Select several entries (December 21, 2026)

Select several entries at once on Windows and Linux: Ctrl-click adds or removes an entry, Shift-click selects a
range. Drag the selection onto a folder, "No folder" or the recycle bin, or use **Move to folder** and **Move to
recycle bin** in the detail pane or the right-click menu. In the recycle bin you can restore or delete several
entries together.

Fix: cloud sync and shared folders work on network folders opened through KDE's Dolphin (kio-fuse).

**Full Changelog**: https://github.com/winctrlaltdel/VaultKeeper/compare/v1.1...v1.2

### v1.1 — VaultKeeper for Linux (December 21, 2026)

VaultKeeper now runs on Arch Linux and other Linux desktops. The vault engine moved into a shared library
(`Core/`), and a new Linux app (`Linux/`, built with Avalonia) uses it, so vaults, cloud sync and shared folders work
across Windows and Linux. Download `VaultKeeper-v1.1-linux-x64.tar.gz` from the release and run `bash install.sh`,
or use the Arch PKGBUILD. See [docs/LINUX.md](docs/LINUX.md) for details and for what differs from Windows.

Fixes: left-clicking a folder in the sidebar now shows its entries again, and a "Pipe is broken" error log after
using the browser add-on is gone.

**Full Changelog**: https://github.com/winctrlaltdel/VaultKeeper/compare/v1.0...v1.1

### v1.0 — First full release (December 21, 2026)

VaultKeeper 1.0 is the first release that isn't a beta. It brings together everything from the b1.x betas: an
encrypted vault on your PC, folders, templates, custom fields and attachments, Windows Hello and badge + fingerprint
unlock, key file or YubiKey, a recovery key, cloud sync, shared folders, backups, import and export, password health
with a breach check, 2FA codes, auto-type, SSH agent support, and auto-login, 2FA fill and passkeys in Firefox,
Chrome and Edge.

#### New since b1.7
- **Chrome Web Store.** The Chrome and Edge add-on can be installed from the Chrome Web Store (Edge can use it too).
  ⋯ → **Chrome and Edge auto-login…** has the link. The unpacked copy still works.
- **Firefox add-on 1.3.0 is signed by Mozilla**, so 2FA fill and passkeys work in regular Firefox.
- **Error reports.** If something goes wrong, VaultKeeper keeps running where it can, saves a log and offers to open
  a problem report. If it closed unexpectedly, it tells you on the next start. Logs never contain vault contents.
  Help → **Open error logs folder** shows them.
- **User guide**: Help → **User guide** opens [docs/USER_GUIDE.md](docs/USER_GUIDE.md).

#### Security
- A security review of the whole app. The printable recovery sheet is now deleted from the Temp folder a few
  minutes after it opens (and on the next start, if VaultKeeper closed first).
- [SECURITY.md](SECURITY.md) explains how your data is protected, what VaultKeeper can't protect against, and how to
  report a problem privately. [PRIVACY.md](PRIVACY.md) lists what ever leaves your PC.
- Ready for code signing: a GitHub Actions build that signs with SignPath once the project is accepted
  (see [docs/CODE_SIGNING.md](docs/CODE_SIGNING.md)). This release is still unsigned.

#### Fixes
- Logins saved from Chrome or Edge were labelled "Saved from Firefox".
- The browser pairing prompt only mentioned Firefox.

#### Updating from a beta
Check for updates in the b1.x betas doesn't recognise "v1.0" as newer, so install it once with the installer below.
It installs over the beta and keeps your vault. From v1.0 on, Check for updates works as before.

#### Downloads
- `VaultKeeper-Setup-v1.0.exe`: Windows installer. It installs over earlier versions, and your vault data isn't touched.
- `VaultKeeper-Firefox-1.3.0.xpi`: the Firefox add-on, signed by Mozilla.
- `VaultKeeper-ChromeEdge-1.3.0.zip`: the Chrome and Edge add-on for Load unpacked (or install it from the Chrome Web Store).

**Full Changelog**: https://github.com/winctrlaltdel/VaultKeeper/compare/b1.7...v1.0

### b1.7 — Sharing (December 21, 2026)

Fourth of the betas on the way to v1.0.

#### New
- **Shared folders.** Right-click a folder → **Share folder…** to keep it in an encrypted share file. Put the file in a folder other people can reach, such as a shared OneDrive, Dropbox or Google Drive folder, or a network drive, and give them the share password (VaultKeeper makes a strong one for you).
  - They choose ⋯ → **Join a shared folder…**, pick the file and enter the password. The folder appears in their vault and stays in step while VaultKeeper is unlocked: after each change, and within 30 seconds of someone else's.
  - **Two-way** lets everyone add, change and delete. **Send only** gives others a copy that only you change. **Receive only** (when joining) keeps your copy matching the file.
  - If two people change the same entry, the newer change wins. An edit beats a deletion, and deleted entries go to the recycle bin, not away for good.
  - Shared folders show a people icon. Right-click → **Shared folder settings…** shows when it last synced, any problem, the share password, and **Stop sharing**.
- **Send securely.** Right-click an entry → **Send securely…** saves it to an encrypted `.vkshare` file you can email or put on a USB stick, with a password to send separately. The other person uses ⋯ → **Import** → **VaultKeeper share file**.

#### Security
- Share files use Argon2id and AES-256-GCM, like backups. Only the current password is shared: old passwords and the entry log stay in your vault.
- Share passwords are kept inside your encrypted vault.

#### Fixes
- The Chrome and Edge add-on folder now includes its icon. Without it, Load unpacked failed.

#### Downloads
- `VaultKeeper-Setup-b1.7.exe`: Windows installer. It installs over earlier versions, and your vault data isn't touched.
- `VaultKeeper-Firefox-1.3.0.xpi`: the Firefox add-on, signed by Mozilla, with logins, 2FA fill and passkeys. Open it in Firefox to install it.
- `VaultKeeper-ChromeEdge-1.3.0.zip`: Chrome and Edge add-on for Load unpacked (also installed next to VaultKeeper.exe).

**Full Changelog**: https://github.com/winctrlaltdel/VaultKeeper/compare/b1.6...b1.7

### b1.6 — Auto-type, Chrome and Edge, passkeys and SSH keys (December 21, 2026)

Third of the betas on the way to v1.0.

#### New
- **Auto-type.** Click into a login box in any app and press **Ctrl+Alt+A**. VaultKeeper finds the entry whose title or website matches the window (or lets you pick one), asks for Windows Hello, then types the username, Tab, the password and Enter. Change or turn off the hotkey in **Settings → Auto-type**.
  - A custom field named `Auto-Type` sets the keys to type, KeePass style, for example `{USERNAME}{TAB}{PASSWORD}{TAB}{TOTP}{ENTER}`. `{DELAY 500}`, `{URL}`, `{TITLE}` and keys like `{TAB 2}` work too. A field named `Auto-Type Window` (for example `*Remote Desktop*`) matches window titles.
- **Chrome and Edge add-on** (⋯ → **Chrome and Edge auto-login…**): the same auto-login, save-login and 2FA fill as the Firefox add-on. It isn't in the Chrome Web Store, so you load it once with **Load unpacked** from the folder VaultKeeper shows.
- **Passkeys.** With the add-on installed, sites that offer "sign in with a passkey" can save the passkey in VaultKeeper and sign in with it after Windows Hello. Passkeys are stored the same way KeePassXC stores them. If VaultKeeper isn't running or has no passkey for the site, the browser's own passkey prompt appears as before.
- **SSH agent.** An entry holding an SSH private key (in a field, the notes or an attachment) shows **Add to SSH agent**, **Remove** and **Copy public key**. Keys go into the Windows OpenSSH agent and are removed when the vault locks or VaultKeeper closes. Tag an entry `ssh-agent` to load its key every time you unlock.
- **Firefox add-on 1.3.0** adds passkeys and fixes the add-on's settings checkbox.

#### Notes
- Auto-type can't type into apps running as administrator unless VaultKeeper runs as administrator too (a Windows rule).
- SSH keys with a passphrase aren't supported yet. Remove the passphrase with `ssh-keygen -p` before storing the key. The Windows "OpenSSH Authentication Agent" service must be running.

#### Downloads
- `VaultKeeper-Setup-b1.6.exe`: Windows installer. It installs over earlier versions, and your vault data isn't touched.
- `VaultKeeper-Firefox-1.3.0.zip`: Firefox add-on with passkeys, for signing on addons.mozilla.org.
- `VaultKeeper-ChromeEdge-1.3.0.zip`: Chrome and Edge add-on (also installed next to VaultKeeper.exe).

**Full Changelog**: https://github.com/winctrlaltdel/VaultKeeper/compare/b1.5...b1.6

### b1.5 — Security tools (December 21, 2026)

Second of the betas on the way to v1.0.

#### New
- **Password health** (⋯ → **Password health…**): a score out of 100 and lists of **weak**, **reused**, **old** (not changed for over a year) and **expired** passwords. Click any entry in the list to open it.
  - **Breach check:** one click checks your passwords against Have I Been Pwned's list of passwords from known data breaches. Only the first 5 characters of each password's SHA-1 fingerprint leave your PC, never the password itself.
- **2FA codes (TOTP).** In the edit form, **Add 2FA code (TOTP)…** takes the setup key or `otpauth://` link a site shows next to its QR code. The entry then shows the current 6-digit code with a countdown and a copy button. 2FA secrets imported from KeePassXC, Bitwarden and 1Password show codes too.
- **Firefox add-on 1.2.0** fills the 2FA code on the step after the password, using the same fingerprint check as the login. It also fills a row of single-digit code boxes. (It needs signing by Mozilla before it installs permanently; until then the signed 1.1.0 add-on keeps working, just without 2FA fill.)
- **Emergency recovery key** (⋯ → **Recovery key…**): a 28-character code that opens your vault if you forget your PIN or password, or lose your key file or YubiKey. **Print recovery sheet** opens a printable page. On the lock screen, **Forgot your PIN? Use recovery key** unlocks with it and then asks for a new PIN. It also works after Windows is reinstalled.
- **Key file or YubiKey** (⋯ → **Key file or YubiKey…**): require a key file (pick one or create a new one) or a YubiKey (HMAC-SHA1 challenge-response in slot 2, as KeePassXC uses) in addition to your PIN or password. Badge + fingerprint unlock and the recovery key still work without it.

#### Security
- The second factor is mixed into the key that unlocks your vault, so the PIN alone can't open it, even with a copy of `vault.db`.
- The recovery key is protected with Argon2id and isn't synced to the cloud copy. Making a new one makes the old one stop working.

#### Downloads
- `VaultKeeper-Setup-b1.5.exe`: Windows installer. It installs over earlier versions, and your vault data isn't touched.
- `VaultKeeper-Firefox-1.1.0.xpi`: the signed Firefox add-on from b1.1 (logins only).
- `VaultKeeper-Firefox-1.2.0.zip`: the new add-on with 2FA fill, for signing on addons.mozilla.org.

**Full Changelog**: https://github.com/winctrlaltdel/VaultKeeper/commits/b1.5

### b1.4 — Import, export, backups and richer entries (December 19, 2026)

First of the betas on the way to v1.0.

#### New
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

#### Security
- **Argon2id** now protects your PIN or password (64 MiB, 3 passes), which makes guessing much slower on graphics cards. Existing vaults switch over the next time you unlock. Backup passphrases use Argon2id too.

#### Other
- VaultKeeper is now licensed under the **GNU GPL v3** so it can use KeePassLib (GPL) for KeePass files.
- Self-tests for import and export, the folder tree and the generator run with every build (`tests\VaultKeeper.Tests`).

#### Downloads
- `VaultKeeper-Setup-b1.4.exe`: Windows installer. It installs over earlier versions, and your vault data isn't touched.
- `VaultKeeper-Firefox-1.1.0.xpi`: the Firefox add-on, signed by Mozilla. It's unchanged since b1.1.

**Full Changelog**: https://github.com/winctrlaltdel/VaultKeeper/commits/b1.4

### b1.3 — Help menu and updates (December 18, 2026)

#### New
- **Help menu** in the top bar: *About VaultKeeper*, *Check for updates…*, *Release notes*, *VaultKeeper on GitHub* and *Report a problem*.
- **About VaultKeeper** shows the version, that VaultKeeper is written in C# with WinUI 3 (Windows App SDK), the .NET and Windows versions, and where your vault is stored.
- **Check for updates** looks for a newer release on GitHub (betas included) and shows its release notes. Click *Download and install* and VaultKeeper downloads the installer, checks it against the release's `SHA256SUMS.txt`, installs it quietly, then closes and reopens on the new version. Your vault isn't touched.

#### For releases
- Update checks read the GitHub Releases of `winctrlaltdel/VaultKeeper`, so the repository has to be public.
- Each release needs a tag like `b1.3` or `1.3`, an installer asset named `VaultKeeper-Setup-<version>.exe`, and ideally `SHA256SUMS.txt` (the `releases/<version>/` folder has both).
- The installer now reopens VaultKeeper after a quiet update (`/SILENT /RELAUNCH=1`).

#### Downloads
- `VaultKeeper-Setup-b1.3.exe`: Windows installer. It installs over earlier versions, and your vault data isn't touched.
- `VaultKeeper-Firefox-1.1.0.xpi`: the Firefox add-on, signed by Mozilla. It's unchanged since b1.1.

**Full Changelog**: https://github.com/winctrlaltdel/VaultKeeper/commits/b1.3

### b1.2 — Installer fix (December 18, 2026)

#### Fixed
- **The installed app closed right after starting.** The b1.1 release build was missing `VaultKeeper.pri`, the file holding the app's compiled screens, so Windows closed VaultKeeper immediately after you opened it. The release build now always includes it.
- **Release builds are checked before packaging.** The release script stops if that file is missing, and launches the build to make sure it starts and stays open before making the installer.

#### Downloads
- `VaultKeeper-Setup-b1.2.exe`: Windows installer. It installs over b1.1, and your vault data isn't touched.
- `VaultKeeper-Firefox-1.1.0.xpi`: the Firefox add-on, signed by Mozilla. It's the same add-on as in b1.1.

No other changes from b1.1. See b1.1 below for everything new in this beta series.

**Full Changelog**: https://github.com/winctrlaltdel/VaultKeeper/commits/b1.2

### b1.1 — Second beta (December 18, 2026)

#### New
- **Cloud sync.** Keep your vault in sync across PCs through Google Drive, OneDrive, Dropbox, iCloud Drive or Box. Turn it on from the cloud button in the top bar, or ⋯ → **Cloud sync…**.
  - VaultKeeper finds the folders of cloud storage apps installed on your PC, or you can pick any synced folder.
  - An encrypted copy, `VaultKeeper\vault.vkvault`, is saved there, and your cloud app uploads it.
  - It syncs when you unlock, a few seconds after each change, within a minute of another PC uploading changes, and when it locks.
  - If two PCs change the same entry before syncing, the most recent change wins. Deletions and every Log line carry over.
- **Open a synced vault on a new PC.** On the first-run screen, choose **Already use VaultKeeper on another PC? Open your synced vault**, pick your cloud storage and enter the sync passphrase. Then choose a PIN or password for that PC.
- **Windows installer.** `VaultKeeper-Setup-b1.1.exe` *(use b1.2: the b1.1 installer's app doesn't start)* installs VaultKeeper for your Windows account, with no admin rights needed. It adds a Start menu shortcut, an optional desktop shortcut and an uninstall entry in Settings → Apps. Uninstalling keeps your vault data in `%LOCALAPPDATA%\VaultKeeper`.
- **Signed Firefox add-on** (unlisted on addons.mozilla.org), so it stays installed when Firefox restarts.
- **Drag and drop** entries onto a folder to move them, or onto *No folder* to take them out.
- **App icon.**
- **Security warning before connecting.** The first time you connect cloud storage, VaultKeeper explains the risks and strongly recommends turning on two-step verification (2FA) for your cloud account. It links to the 2FA settings for Google, Microsoft, Dropbox and Apple.
- **Sync status** in the top bar: *Synced just now*, *Syncing…* or *Sync problem*.
- **Firefox auto-login.** With the VaultKeeper add-on (in the `FirefoxExtension` folder), opening the login page of a saved site shows a Windows Hello fingerprint prompt. VaultKeeper then fills in the username or email and password and signs you in.
  - It works with two-step logins (email page, then password page) using one fingerprint.
  - If several logins match a site, it lets you pick one. The add-on's toolbar button can also fill the current page on demand.
  - Set it up from ⋯ → **Firefox auto-login…**: click Connect Firefox, load the add-on, then click **Connect** in the add-on and approve it in VaultKeeper. Both show the same code.
- **Save logins from Firefox.** When you sign in or create an account with a login that isn't in your vault, Firefox offers to **Save** it, or to **Update** the saved password if you used a different one. It also offers **Never for this site** and **Not now**.
  - Saved logins go into *No folder*, named after the site, with the tag `firefox`.
  - Updating a password asks for your fingerprint first. The add-on's toolbar popup can turn the offers off, or re-allow sites you blocked.
- **Badge + fingerprint unlock (KSI keyboards with WAVE ID).** Enroll from ⋯ → **Badge + fingerprint unlock…**. On the lock screen, tap your badge, then touch the fingerprint reader. Your PIN or password still works.

#### Security
- The cloud copy is locked with a separate **sync passphrase** (12+ characters, PBKDF2-SHA256 + AES-256-GCM), because it can't use your PC's Windows protection. Entries stay encrypted exactly as on your PC.
- Your PIN, Windows-protected key, lockout counters and sync settings never leave your PC.
- Sync stops if the cloud folder holds a different vault, so one vault can't overwrite another.
- Fingerprints are enrolled and stored by Windows Hello. VaultKeeper never sees them.
- Badge + fingerprint unlock wraps the vault key with a key made from **both** your Windows Hello key and the badge number, so neither one alone can open the vault. It stays on this PC and is never synced.
- Auto-login only fills sites whose address matches the entry's URL: the same domain or a subdomain, and https entries only on https pages. The site address comes from Firefox, not from the page. Every fill asks for your fingerprint.
- The add-on must be approved in VaultKeeper before it can ask for anything. It talks to VaultKeeper through Firefox's native messaging and a connection only your Windows account can open.

#### Changes
- The vault database is upgraded automatically (schema v2) the first time you open this version.

#### Known limitations
- Auto-login needs VaultKeeper to be open and unlocked. It still locks after 5 minutes without activity in its own window.
- The badge is needed to unlock VaultKeeper, but not for each auto-login. The WAVE ID reader types the badge number into whichever window is in front, which during auto-login is the website.
- Until the add-on is signed by Mozilla, Firefox removes it when it restarts. Reload it from `about:debugging`.

**Full Changelog**: https://github.com/winctrlaltdel/VaultKeeper/commits/b1.1

### b1.0 — First beta (December 17, 2026)

The first public beta of VaultKeeper. Everything is stored and encrypted locally on your PC, with no account, cloud or sync.

#### New
- **Encrypted vault.** Unlock with a 4–8 digit PIN or a password of 8+ characters, chosen on first run. You can change it later from the ⋯ menu.
- **Folders.** Create, rename and delete folders. Built-in views: *All items* (grouped by folder), *Expiring / expired* and *No folder*.
- **Entries.** Name/title, username, password, URL, tags, notes, an optional expiration date and an icon.
- **Read-only by default.** Selecting an entry shows it read-only. Use **Edit** (Ctrl+E) to change it.
- **Entry log.** The **Log** button shows when the entry was created, when its password changed, which fields were updated, expiration changes and folder moves.
- **Icons.** 30 built-in icons in 12 colors, or your own image (up to 512 KB).
- **Search.** Matches name, username, URL and tags. `#tag` searches tags only.
- **Expiration warnings.** Entries expiring within 14 days get a badge and a warning.
- **Password generator.** 20 random characters, with at least one of each character type.
- **Right-click menus.**
  - Folder list: new folder, new entry in a folder, rename folder, delete folder.
  - Entry list: new entry, edit, clone, move to folder, copy username, password or URL, open website, view log, delete.
- **Keyboard shortcuts.** Ctrl+N new entry · Ctrl+F search · Ctrl+E edit · Ctrl+S save · Esc cancel · Ctrl+L lock · Shift+F10 context menu.

#### Security
- Your PIN or password is never stored. It's run through PBKDF2-SHA256 (600,000 iterations) to unlock a random 256-bit vault key.
- All entry data is encrypted with AES-256-GCM, including titles, tags, notes, icons, folder names and logs.
- The vault key is also protected with Windows DPAPI, so a copied vault file can't be opened under another Windows account or PC.
- Auto-lock after 5 minutes of inactivity.
- Copied passwords are kept out of Windows clipboard history and cleared after 30 seconds.
- After 5 wrong unlock attempts, the lock screen makes you wait before trying again, starting at 30 seconds and growing.

#### Requirements
- Windows 10 version 1809 or later, or Windows 11 (x64).
- To build from source: .NET 10 SDK. See *Build and run* below.

#### Known limitations
- A vault only opens on the PC and Windows account that created it. There's no export/import yet, so you can't move it to another PC. *(Cloud sync in b1.1 covers this.)*
- If you forget your PIN or password, your vault can't be recovered.
- Old passwords aren't kept. The log records only that a password changed and when.

**Full Changelog**: https://github.com/winctrlaltdel/VaultKeeper/commits/b1.0

---

## Features

- **Folders and subfolders**: create, rename, move and delete. Built-in views: *All items* (grouped by folder), *Expiring / expired*, *No folder* and *Recycle bin*.
- **Entries**: name/title, username, password, URL, tags, notes, optional expiration date, an icon, custom fields (hidden or visible) and attachments. Templates for logins, cards, Wi-Fi, licenses, secure notes and SSH keys.
- **Import / export**: KeePass and KeePassXC (`.kdbx`), CSV from Bitwarden, 1Password, LastPass, Chrome, Edge and Firefox, and Bitwarden JSON. Export to encrypted KeePass or plain CSV.
- **Encrypted backups**: on demand or automatic, restorable on any PC with the backup passphrase.
- **Read-only by default**: selecting an entry shows it read-only. Click **Edit** (Ctrl+E) to change it.
- **Log**: the **Log** button shows the entry's history: created, password changed, fields updated, expiration set or removed, moved between folders, deleted and restored. It also lists the last 20 passwords, which you can reveal or copy.
- **Icons**: 30 built-in glyphs × 12 colors, or your own image (PNG/JPG/ICO/BMP/GIF, up to 512 KB).
- **Search**: matches name, username, URL, tags and visible custom fields. `#tag` searches tags only. Separate words with spaces to narrow the search.
- **Expiration**: entries expiring within 14 days get a badge and a warning in the detail view.
- **Password generator**: random passwords or EFF word-list passphrases, with a strength estimate.
- **Unlock options**: PIN or password, Windows Hello (badge + fingerprint), an extra key file or YubiKey, and a printable emergency recovery key.
- **Cloud sync** between your PCs through Google Drive, OneDrive, Dropbox, iCloud Drive or Box, end-to-end encrypted.
- **Shared folders** with other people through an encrypted share file, and **Send securely** for one-off sharing.
- **Password health**: weak, reused, old and expired passwords, plus a Have I Been Pwned breach check.
- **2FA codes (TOTP)** with a live code and countdown.
- **Browser add-ons** for Firefox, Chrome and Edge: auto-login after Windows Hello, 2FA code fill, save prompts and passkeys.
- **Auto-type** into any app with a global hotkey, with KeePass-style sequences.
- **SSH agent**: add keys from your vault to the Windows OpenSSH agent.
- **Error logs** without vault contents, and a problem-report prompt.
- **Safety extras**: auto-lock (default 5 minutes, and when Windows locks or sleeps); copied passwords stay out of Windows clipboard history and clear after 30 seconds (adjustable); lock-screen throttling after 5 wrong attempts.

Shortcuts: **Ctrl+N** new entry · **Ctrl+F** search · **Ctrl+E** edit · **Ctrl+S** save · **Esc** cancel · **Ctrl+L** lock.

## Build and run

Requirements:
- Windows 10 1809+ / Windows 11
- Visual Studio 2022 (17.14+) or 2026 with the **WinUI application development** workload
- .NET 10 SDK

In Visual Studio: open `VaultKeeper.csproj`, pick **x64** in the platform dropdown, and press F5.

From the command line:

```powershell
dotnet build -p:Platform=x64
dotnet run   -p:Platform=x64
```

The package versions in the `.csproj` are floating (`1.8.*`, `10.0.*`), so they restore to the latest patch. Once it builds, pin them to the exact versions you got.

### Linux

See [docs/LINUX.md](docs/LINUX.md). In short: install the .NET 10 SDK (`sudo pacman -S dotnet-sdk-10.0` on Arch) and
run `packaging/linux/install.sh`, or `makepkg -si` in `packaging/arch`.

## Where the data lives

`%LOCALAPPDATA%\VaultKeeper\vault.db` (menu ⋯ → *Open data folder*).

It isn't stored next to the .exe on purpose. `Program Files` is read-only for normal users, and an install or update can wipe it. `%LOCALAPPDATA%` is the per-user location Windows intends for this kind of data.

**Backups**: use ⋯ → **Backups…**. Backups are encrypted with a backup passphrase and open on any PC. A plain copy of `vault.db` only opens under **the same Windows account** (see DPAPI below).

## Security design

The PIN or password is **never stored** in any form, not even as a hash. Instead:

```
PIN / password ──Argon2id (64 MiB, 3 passes, 2 lanes), random 16-byte salt──► key-encryption key (KEK, in memory only)

random 256-bit vault key ──AES-256-GCM with the KEK──► wrapped key
wrapped key ──Windows DPAPI (CurrentUser)──► stored in the `meta` table
```

- **Unlocking**: VaultKeeper derives the KEK from what you type and tries to unwrap the vault key. The AES-GCM authentication tag only verifies with the correct PIN, so the check needs no stored hash.
- **Everything sensitive is encrypted** with the vault key using AES-256-GCM (random nonce per write): titles, usernames, passwords, URLs, tags, notes, icons, folder names and history rows. The database itself only holds random IDs, timestamps and ciphertext. Each record's ID is bound in as associated data, so ciphertexts can't be swapped between rows.
- **Why DPAPI matters**: a 4-digit PIN has only 10,000 possibilities. Against a stolen database file, any key-derivation function alone falls to brute force in minutes. Wrapping with DPAPI ties the file to your Windows login, so a copied `vault.db` can't be attacked offline unless the attacker also has your Windows account. The lockout on the lock screen deals with guessing on the machine itself.
- **Changing the PIN/password** re-wraps the same vault key, so no entries need re-encrypting.
- SQLite runs with `secure_delete = ON`, so deleted records get overwritten with zeros instead of lingering in free pages.
- The vault key is zeroed in memory when the app locks or closes.

### Known limitations / possible next steps

- **Moving to a new PC**: DPAPI blobs don't move between machines. Use cloud sync, an encrypted backup, or a KeePass export.
- Vaults created before b1.4 used PBKDF2-SHA256 (600,000 iterations); they're re-wrapped with Argon2id on the next unlock. The cloud sync copy still uses PBKDF2 so older versions on other PCs can open it.
- Decrypted entries stay in managed memory (strings) while the vault is unlocked. That's typical for .NET apps, but it isn't immune to memory dumps.

## Project layout

```
App.xaml(.cs)            app entry point
MainWindow.xaml(.cs)     frame host, navigation, auto-lock, closing dialogs on lock
Views/SetupPage          first run: choose PIN (4-8 digits) or password (8+ chars)
Views/LockPage           unlock screen with lockout countdown
Views/VaultPage          main screen: folders | entry list | view / edit pane
Services/CryptoService   Argon2id, PBKDF2, AES-GCM, blob format
Services/ImportExport    KeePass (KeePassLib), CSV and Bitwarden import/export
Services/VaultService.Transfer  importing into the vault, encrypted backups and restore
Views/TransferDialogs    import, export and backup dialogs
Views/GeneratorDialog    password and passphrase generator
tests/VaultKeeper.Tests  self-tests (run by build.bat)
Services/VaultService    key hierarchy, unlock/lock, encrypted CRUD, history diffing
Services/VaultDatabase   SQLite schema and queries (encrypted blobs only)
Services/ClipboardService  history-excluded copy with auto-clear
Models/                  EntryData (encrypted payload), VaultEntry (UI model), icons, etc.
Helpers/                 colors, images, URLs, formatting, password generator
Core/                    the shared vault engine as a library (links the portable Services and Models files)
Linux/                   the Linux app (Avalonia): views, keyring, screen-lock watcher, browser registration
packaging/               Arch PKGBUILD, Linux install script and menu entry
```

## License

VaultKeeper is free software under the [GNU General Public License v3](LICENSE).

It uses [KeePassLib](https://keepass.info/) (GPL v2 or later) through the `pt.KeePassLibStd` package for Argon2id and KeePass files, and the [EFF large word list](https://www.eff.org/dice) (CC BY 3.0 US) for passphrases.
