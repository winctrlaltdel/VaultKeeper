# Security

## Reporting a problem

Please report security problems privately: on GitHub, open the **Security** tab of this repository and choose
**Report a vulnerability**. Please don't open a public issue for them.

## How VaultKeeper protects your data

| What | How |
|---|---|
| Vault file (`%LOCALAPPDATA%\VaultKeeper\vault.db`) | Every entry, folder and log line is encrypted separately with AES-256-GCM, bound to its row so encrypted pieces can't be swapped around. |
| Vault key | A random 256-bit key. It's wrapped with a key made from your PIN or password with Argon2id (64 MiB, 3 passes), and that is wrapped again with Windows DPAPI for your Windows account. |
| Key file or YubiKey (optional) | Mixed into the key that unwraps the vault key, so the PIN alone isn't enough. |
| Wrong PIN guesses | After 5 wrong tries, each further try waits longer, up to 15 minutes. |
| Recovery key (optional) | 28 random characters, Argon2id-wrapped. Not bound to the PC and never synced. |
| Cloud sync, backups, shared folders | Encrypted with their own passphrase or password (at least 12 characters) through Argon2id and AES-256-GCM. Your cloud provider only sees encrypted files. |
| Clipboard | Copied passwords are kept out of Windows clipboard history and cloud clipboard, and cleared after 30 seconds (adjustable). |
| Browser add-ons | Talk only to VaultKeeper on the same PC, through native messaging and a named pipe limited to your Windows account. Each add-on must be paired once (you compare a code). Every fill needs Windows Hello. Saved https logins are never filled on http pages. |
| Passkeys | ES256 keys stored encrypted in the entry, in the same fields KeePassXC uses. |
| Locking | Locks after inactivity, when Windows locks and when the PC sleeps (each adjustable). Locking wipes the key from memory, removes SSH keys from the agent and clears a copied password. |
| Logs | Error logs (Help → Open error logs folder) hold the error and where in the code it happened, never vault contents. |

## What it doesn't protect against

- **Malware running as you.** A program running in your Windows session can read the screen, log keystrokes,
  read the clipboard or ask DPAPI to unwrap data. No password manager can fully defend against that.
- **A short PIN, if someone also has your Windows account.** DPAPI ties the vault to your Windows login, so a copy
  of `vault.db` alone is useless. But someone who has both the file and your Windows account can try every 4-digit
  PIN in a few hours. Use a longer PIN, a password, or add a key file or YubiKey if that worries you.
- **Subdomains.** A login saved for `example.com` is offered on `anything.example.com` too, like other password
  managers do. Save the exact host if you don't trust a site's subdomains.
- **People you share a folder with.** Anyone with a share file and its password can read everything in it and keep
  a copy. Stopping sharing doesn't take back what they already have; change those passwords.

## Building it yourself

Releases are built from this repository with `release.bat`. Each release lists SHA-256 checksums in
`SHA256SUMS.txt`, and **Check for updates** refuses an installer whose checksum doesn't match.
