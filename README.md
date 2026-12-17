# VaultKeeper

A local password manager for Windows 11, built with C#, WinUI 3 (Windows App SDK) and SQLite.

**Current version: b1.0** (beta)

## Patch notes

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
- A vault only opens on the PC and Windows account that created it. There's no export/import yet, so you can't move it to another PC.
- If you forget your PIN or password, your vault can't be recovered.
- Old passwords aren't kept. The log records only that a password changed and when.

---

## Features

- **Folders**: create, rename and delete. Built-in views: *All items* (grouped by folder), *Expiring / expired* and *No folder*.
- **Entries**: name/title, username, password, URL, tags, notes, optional expiration date and an icon.
- **Read-only by default**: selecting an entry shows it read-only. Click **Edit** (Ctrl+E) to change it.
- **Log**: the **Log** button shows the entry's history: created, password changed, fields updated, expiration set or removed, moved between folders. Old passwords are not kept; only the fact and the date of each change.
- **Icons**: 30 built-in glyphs × 12 colors, or your own image (PNG/JPG/ICO/BMP/GIF, up to 512 KB).
- **Search**: matches name, username, URL and tags. `#tag` searches tags only. Separate words with spaces to narrow the search.
- **Expiration**: entries expiring within 14 days get a badge and a warning in the detail view.
- **Password generator**: 20 random characters, with at least one of each character type.
- **Safety extras**: auto-lock after 5 minutes idle; copied passwords stay out of Windows clipboard history and clear after 30 seconds; lock-screen throttling after 5 wrong attempts.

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

## Where the data lives

`%LOCALAPPDATA%\VaultKeeper\vault.db` (menu ⋯ → *Open data folder*).

It isn't stored next to the .exe on purpose. `Program Files` is read-only for normal users, and an install or update can wipe it. `%LOCALAPPDATA%` is the per-user location Windows intends for this kind of data.

**Backups**: copy `vault.db` while the app is closed. The copy only opens under **the same Windows account** (see DPAPI below). If you plan to move to a new PC, see the limitations at the end.

## Security design

The PIN or password is **never stored** in any form, not even as a hash. Instead:

```
PIN / password ──PBKDF2-HMAC-SHA256, 600,000 iterations, random 16-byte salt──► key-encryption key (KEK, in memory only)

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

- **Moving to a new PC**: DPAPI blobs don't move between machines. An *Export / Import* feature (an encrypted file protected by a separate export password) would be the right way to add this.
- **Argon2id** is more resistant to GPU guessing than PBKDF2. Swapping it in needs a NuGet package (e.g. `Konscious.Security.Cryptography.Argon2`). The `kdf` meta value is already there so the format can be migrated.
- Decrypted entries stay in managed memory (strings) while the vault is unlocked. That's typical for .NET apps, but it isn't immune to memory dumps.
- **Windows Hello** unlock would be a natural addition, using `KeyCredentialManager` to protect an extra copy of the wrapped key.
- Old password values aren't kept in the log. That could be added as encrypted "previous passwords" if you want it.

## Project layout

```
App.xaml(.cs)            app entry point
MainWindow.xaml(.cs)     frame host, navigation, auto-lock, closing dialogs on lock
Views/SetupPage          first run: choose PIN (4-8 digits) or password (8+ chars)
Views/LockPage           unlock screen with lockout countdown
Views/VaultPage          main screen: folders | entry list | view / edit pane
Services/CryptoService   PBKDF2, AES-GCM, blob format
Services/VaultService    key hierarchy, unlock/lock, encrypted CRUD, history diffing
Services/VaultDatabase   SQLite schema and queries (encrypted blobs only)
Services/ClipboardService  history-excluded copy with auto-clear
Models/                  EntryData (encrypted payload), VaultEntry (UI model), icons, etc.
Helpers/                 colors, images, URLs, formatting, password generator
```
