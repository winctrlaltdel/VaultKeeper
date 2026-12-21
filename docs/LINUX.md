# VaultKeeper on Linux

VaultKeeper runs on Arch Linux (and most other desktop distributions) as a native app built with
[Avalonia](https://avaloniaui.net/). It uses the same vault engine as the Windows app, so the vault format, cloud
sync, shared folders, backups, import and export all work the same, and a vault synced from Windows opens on Linux and
the other way round.

## Install

### Release download (any distribution, per user, no root)

Download `VaultKeeper-v1.1-linux-x64.tar.gz` from the
[releases page](https://github.com/winctrlaltdel/VaultKeeper/releases/latest), then:

```sh
tar xzf VaultKeeper-v1.1-linux-x64.tar.gz
cd VaultKeeper-v1.1-linux-x64
bash install.sh                # installs to ~/.local/lib/vaultkeeper, adds a menu entry and ~/.local/bin/vaultkeeper
bash install.sh --uninstall    # removes the app, keeps your vault
```

It includes everything it needs, the .NET runtime too.

### Arch Linux (PKGBUILD)

```sh
git clone https://github.com/winctrlaltdel/VaultKeeper.git
cd VaultKeeper/packaging/arch
makepkg -si
```

The package builds from the tagged release named in the PKGBUILD, installs to `/usr/lib/vaultkeeper`, adds the
`vaultkeeper` command and a menu entry, and uses Arch's `dotnet-runtime-10.0`.

Recommended extras: `libsecret` (so the device key goes into GNOME Keyring or KWallet) and `xdg-utils`.

### From a checkout (per user, no root)

```sh
sudo pacman -S dotnet-sdk-10.0        # or your distribution's .NET 10 SDK
packaging/linux/install.sh            # builds and installs to ~/.local/lib/vaultkeeper
packaging/linux/install.sh --uninstall
```

`install.sh` bundles the .NET runtime unless you pass `--framework`. Uninstalling keeps your vault.

## Where the data lives

| What | Where |
| --- | --- |
| Vault, settings, backups | `~/.local/share/VaultKeeper` |
| Error logs | `~/.local/share/VaultKeeper/Logs` |
| Device key (only without a keyring) | `~/.config/VaultKeeper/device.key` (readable only by you) |

## How unlocking works on Linux

The vault key is protected the same way as on Windows: by your PIN or password (Argon2id), optionally a key file or
YubiKey, and a key that belongs to this computer and user. On Windows that last key comes from DPAPI. On Linux it is a
random key kept in the desktop keyring (GNOME Keyring, KWallet, or anything else that speaks the Secret Service API,
through `secret-tool` from `libsecret`).

Without a keyring, the key is kept in `~/.config/VaultKeeper/device.key`, readable only by your user. VaultKeeper
tells you when this happens. A file is easier to copy than a keyring entry, so use a password or a longer PIN, or add
a key file or YubiKey.

Moving to a new computer works through cloud sync or a backup plus your recovery key, as on Windows. Copying the
vault file alone isn't enough, because the device key stays behind.

## What's different from Windows

- **No Windows Hello.** Browser fills ask for an OK in VaultKeeper's own window instead.
- **No auto-type.** Linux desktops (Wayland in particular) don't let apps type into other windows. Use the browser
  add-on, or copy and paste.
- **Locking** follows the screen locker and sleep through D-Bus (`org.freedesktop.ScreenSaver` and logind). The
  settings are called "Lock when the screen locks" and "Lock when the computer goes to sleep".
- **Clipboard.** Copied passwords are marked as secret, so KDE's Klipper and other clipboard managers that respect
  the hint keep them out of their history. They are cleared after the time set in Settings.
- **Cloud folders.** VaultKeeper finds Dropbox, Nextcloud, ownCloud, OneDrive, Google Drive, MEGA, pCloud and
  Syncthing folders in your home folder. Any other synced folder works too: pick it by hand.
- **SSH agent.** Keys tagged `#ssh-agent` are added to the agent named in `SSH_AUTH_SOCK` while the vault is open.
- **YubiKey.** Challenge-response needs access to the key's HID device. If VaultKeeper doesn't see your YubiKey,
  install `yubikey-manager` (its udev rules give your user access) and plug it in again.

## Browser auto-login

⋯ → **Browser auto-login** → **Firefox…** or **Chrome, Chromium, Brave, Edge…** registers VaultKeeper with the browser. It writes the
native messaging file to `~/.mozilla/native-messaging-hosts` (also LibreWolf, Waterfox and Floorp) or to the
`NativeMessagingHosts` folder of Chrome, Chromium, Brave, Edge, Vivaldi and Opera under `~/.config`.

Firefox or Chromium installed as a Snap or Flatpak can't start other programs, so auto-login needs the regular
package (`pacman -S firefox` or `chromium` on Arch).

## Building by hand

```sh
dotnet build Linux/VaultKeeper.Linux.csproj
dotnet run --project Linux/VaultKeeper.Linux.csproj
dotnet run --project tests/VaultKeeper.Tests       # the shared vault engine's tests
```

`VAULTKEEPER_NO_KEYRING=1` makes VaultKeeper use the device key file even when a keyring is available (for testing).
