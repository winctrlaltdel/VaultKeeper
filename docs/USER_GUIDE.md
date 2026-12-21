# VaultKeeper user guide

VaultKeeper keeps your passwords in an encrypted vault on your Windows PC. This guide walks through everything it
can do. Menu names in **bold** are what you click: ⋯ is the "More options" button at the top right.

## Getting started

1. Install with `VaultKeeper-Setup-<version>.exe` from the [releases page](https://github.com/winctrlaltdel/VaultKeeper/releases).
   It installs for your Windows account only and doesn't need admin rights.
2. On first start, choose a **PIN** (4 to 8 digits) or a **password** (8 characters or more). You'll type it to
   unlock VaultKeeper. A longer one is safer.
3. Make a **recovery key** right away: ⋯ → **Recovery key…** → print the sheet and keep it somewhere safe. It's the
   only way back in if you forget your PIN.

Shortcuts: **Ctrl+N** new entry, **Ctrl+F** search, **Ctrl+E** edit, **Ctrl+S** save, **Esc** cancel, **Ctrl+L** lock.

## Entries

- **New entry** offers templates: login, payment card, Wi-Fi, software license, secure note and SSH key.
- Every entry can have custom fields (mark sensitive ones as protected), file attachments up to 5 MB, tags, notes,
  an expiry date and an icon or your own picture.
- The **log** of each entry (right-click → **View log**) lists every change, and keeps old passwords.
- The **password generator** makes random passwords or easy-to-type passphrases.
- Deleted entries go to the **Recycle bin** first. Settings decide when they're removed for good.
- Right-click anything for more: clone, move to folder, copy username or password, open website, send securely.

Copied passwords are kept out of Windows clipboard history and cleared after 30 seconds (adjustable in Settings).

## Folders

Make folders and subfolders with right-click → **New folder** / **New subfolder**. Drag entries onto a folder to
move them, or drag folders to nest them. **Expiring / expired** shows entries that need a new password soon.

## Unlocking

- **PIN or password** is always available. Change it with ⋯ → **Change PIN or password**.
- **Badge + fingerprint** (⋯ → **Badge + fingerprint unlock…**) unlocks with Windows Hello, for example a
  fingerprint reader or an ID badge reader that works with Windows Hello.
- **Key file or YubiKey** (⋯ → **Key file or YubiKey…**) adds a second factor: the PIN alone no longer opens the
  vault. A YubiKey uses HMAC-SHA1 challenge-response in slot 2, like KeePassXC.
- **Forgot your PIN?** On the lock screen choose **Forgot your PIN? Use recovery key**, type the key from your sheet, then pick a new PIN.

VaultKeeper locks itself after 5 minutes without activity, when Windows locks and when the PC sleeps. Change these
in ⋯ → **Settings…**.

## 2FA codes

In the edit form, **Add 2FA code (TOTP)…** takes the setup key or `otpauth://` link a site shows next to its QR
code. The entry then shows the current 6-digit code with a countdown and a copy button. The browser add-ons fill
it in for you.

## Password health

⋯ → **Password health…** scores your vault and lists weak, reused, old (over a year) and expired passwords.
**Check for breached passwords** compares your passwords with Have I Been Pwned's list of leaked passwords. Only the first 5
characters of each password's SHA-1 fingerprint leave your PC.

## Browser auto-login (Firefox, Chrome, Edge)

1. Install the add-on:
   - **Firefox:** ⋯ → **Firefox auto-login…** and follow the steps, or open the signed `.xpi` from the release.
   - **Chrome and Edge:** ⋯ → **Chrome and Edge auto-login…** → **Connect Chrome and Edge**, then install the
     add-on from the Chrome Web Store link there (Edge can use it too), or load the bundled copy unpacked.
2. Click the VaultKeeper button in the browser toolbar → **Connect**, check that both show the same code, and
   approve it in VaultKeeper.

From then on, on a site you've saved, the add-on asks for your fingerprint and fills the login. On the next page
it fills the 2FA code. When you sign in somewhere new or change a password, it offers to save it.

**Passkeys:** when a site offers to create a passkey, VaultKeeper can save it (after Windows Hello), and use it
the next time you sign in. If VaultKeeper has no passkey for the site, or isn't running, the browser's own passkey
prompt appears as usual. Passkeys are stored the same way KeePassXC stores them.

## Auto-type (any app)

Click into a login box in any program and press **Ctrl+Alt+A**. VaultKeeper finds the entry whose title or website
matches the window (or asks which one), checks your fingerprint, then types the username, Tab, the password and
Enter. Change or turn off the hotkey in ⋯ → **Settings…**.

For a different sequence, add a custom field named `Auto-Type`, for example
`{USERNAME}{TAB}{PASSWORD}{TAB}{TOTP}{ENTER}`. You can use `{URL}`, `{TITLE}`, `{DELAY 500}` and keys such as
`{TAB 2}`, `{ENTER}`, `{ESC}` and the arrow keys. A field named `Auto-Type Window` (for example
`*Remote Desktop*`) decides which window titles the entry matches.

Windows doesn't let auto-type type into programs running as administrator unless VaultKeeper does too.

## SSH keys

Store a private key in an entry (the SSH key template, a field, the notes or an attachment). The entry then shows
**Add to SSH agent**, **Remove** and **Copy public key**. Keys go into the Windows OpenSSH agent (turn on the
"OpenSSH Authentication Agent" service) and are removed when VaultKeeper locks or closes. Tag an entry `ssh-agent`
to load its key every time you unlock. Keys with a passphrase aren't supported yet; remove it with
`ssh-keygen -p` first.

## Cloud sync between your PCs

⋯ → **Cloud sync…** keeps an encrypted copy of your vault in Google Drive, OneDrive, Dropbox, iCloud Drive or Box,
protected by a sync passphrase. On your other PC, install VaultKeeper, open its cloud sync setup and connect it to the same folder with the same
passphrase. Changes sync a few seconds after you make them.

## Shared folders

Right-click a folder → **Share folder…** to share it with other people:

1. Choose where the share file goes: a folder the others can reach, such as a shared OneDrive or Dropbox folder.
2. Choose **Two-way** (everyone can change it) or **Send only** (only you change it).
3. Give the others the share password, a different way than the file (for example by text message).

They choose ⋯ → **Join a shared folder…**, pick the file and type the password. The folder appears in their vault
and stays in step while VaultKeeper is unlocked. Shared folders show a people icon; right-click →
**Shared folder settings…** shows when it last synced and lets you stop sharing.

Only the current password is shared; old passwords and the log stay in your own vault.

## Sending one entry

Right-click an entry → **Send securely…** saves it to an encrypted `.vkshare` file with a password. Send the file
and the password separately. The other person opens it with ⋯ → **Import** → **VaultKeeper share file**.

## Import, export and backups

- ⋯ → **Import**: KeePass/KeePassXC (`.kdbx`), CSV from Bitwarden, 1Password, LastPass, Chrome, Edge, Firefox and
  KeePassXC, Bitwarden JSON, and VaultKeeper share files. Entries you already have are skipped.
- ⋯ → **Export**: an encrypted KeePass database, or an unencrypted CSV (after a warning).
- ⋯ → **Backups…**: set a backup passphrase, back up now, restore, and turn on automatic backups when the vault locks.

## Updates and problems

- Help → **Check for updates…** downloads and installs a new version after checking its checksum.
- If something goes wrong, VaultKeeper saves an error log (Help → **Open error logs folder**). Logs contain the
  error and where it happened, not your passwords. Attach one to a report via Help → **Report a problem**.

See [SECURITY.md](../SECURITY.md) for how your data is protected and [PRIVACY.md](../PRIVACY.md) for what leaves
your PC.
