## VaultKeeper b1.5 (beta)

Second of the betas on the way to v1.0.

### New
- **Password health** (⋯ → **Password health…**): a score out of 100 and lists of **weak**, **reused**, **old** (not changed for over a year) and **expired** passwords. Click any entry in the list to open it.
  - **Breach check:** one click checks your passwords against Have I Been Pwned's list of passwords from known data breaches. Only the first 5 characters of each password's SHA-1 fingerprint leave your PC, never the password itself.
- **2FA codes (TOTP).** In the edit form, **Add 2FA code (TOTP)…** takes the setup key or `otpauth://` link a site shows next to its QR code. The entry then shows the current 6-digit code with a countdown and a copy button. 2FA secrets imported from KeePassXC, Bitwarden and 1Password show codes too.
- **Firefox add-on 1.2.0** fills the 2FA code on the step after the password, using the same fingerprint check as the login. It also fills a row of single-digit code boxes. (It needs signing by Mozilla before it installs permanently; until then the signed 1.1.0 add-on keeps working, just without 2FA fill.)
- **Emergency recovery key** (⋯ → **Recovery key…**): a 28-character code that opens your vault if you forget your PIN or password, or lose your key file or YubiKey. **Print recovery sheet** opens a printable page. On the lock screen, **Forgot your PIN? Use recovery key** unlocks with it and then asks for a new PIN. It also works after Windows is reinstalled.
- **Key file or YubiKey** (⋯ → **Key file or YubiKey…**): require a key file (pick one or create a new one) or a YubiKey (HMAC-SHA1 challenge-response in slot 2, as KeePassXC uses) in addition to your PIN or password. Badge + fingerprint unlock and the recovery key still work without it.

### Security
- The second factor is mixed into the key that unlocks your vault, so the PIN alone can't open it, even with a copy of `vault.db`.
- The recovery key is protected with Argon2id and isn't synced to the cloud copy. Making a new one makes the old one stop working.

### Downloads
- `VaultKeeper-Setup-b1.5.exe`: Windows installer. It installs over earlier versions, and your vault data isn't touched.
- `VaultKeeper-Firefox-1.1.0.xpi`: the signed Firefox add-on from b1.1 (logins only).
- `VaultKeeper-Firefox-1.2.0.zip`: the new add-on with 2FA fill, for signing on addons.mozilla.org.

**Full Changelog**: https://github.com/winctrlaltdel/VaultKeeper/commits/b1.5

