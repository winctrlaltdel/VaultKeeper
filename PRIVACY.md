# VaultKeeper privacy policy

Last updated: December 21, 2026

VaultKeeper is a password manager that runs on your Windows PC. This policy covers the VaultKeeper app and its
browser add-ons for Firefox, Chrome and Edge.

## What we collect

Nothing. VaultKeeper has no account, no server and no analytics. The developer never receives your passwords,
logins, browsing activity or any other data.

## What stays on your PC

- Your vault (logins, passwords, 2FA secrets, passkeys, notes and files) is stored encrypted on your PC.
- The browser add-on talks only to the VaultKeeper app on the same PC, through the browser's native messaging. It
  reads the login form on the page you're on so it can fill it, and it sends the site's address to the app so the
  app can find the matching login. Nothing is filled until Windows Hello confirms it's you.
- The add-on stores a few settings in the browser: whether to offer to save new logins, sites you chose never to
  save, and a random key that pairs it with your VaultKeeper app.

## When data leaves your PC

Only when you turn these on:

- **Cloud sync and shared folders** write an encrypted copy to a cloud folder you choose (such as OneDrive or
  Dropbox). It's encrypted with a passphrase you choose, and your cloud provider's privacy policy applies to that
  storage.
- **Breach check** in Password health sends the first 5 characters of each password's SHA-1 fingerprint to Have I
  Been Pwned (api.pwnedpasswords.com). Your passwords themselves are never sent.
- **Check for updates** asks GitHub for the latest VaultKeeper release.

## Selling and sharing

Your data is not sold, shared with anyone, or used for advertising, creditworthiness or any purpose other than
signing you in.

## Contact

Questions: open an issue at https://github.com/winctrlaltdel/VaultKeeper/issues
