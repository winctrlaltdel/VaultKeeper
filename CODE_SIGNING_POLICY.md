# Code signing policy

Free code signing provided by [SignPath.io](https://about.signpath.io/), certificate by
[SignPath Foundation](https://signpath.org/).

## What gets signed

Only files built from this repository by its GitHub Actions workflow (`.github/workflows/release.yml`):
`VaultKeeper.exe` and the `VaultKeeper-Setup-<version>.exe` installer. Nothing else is signed with this certificate.

## Team roles

| Role | Members |
|---|---|
| Authors (may change the source without further review) | [winctrlaltdel](https://github.com/winctrlaltdel) |
| Reviewers (review every change from anyone else) | [winctrlaltdel](https://github.com/winctrlaltdel) |
| Approvers (approve each signing request) | [winctrlaltdel](https://github.com/winctrlaltdel) |

All team members use multi-factor authentication for GitHub and SignPath. Every signing request is approved by hand.

## Privacy

VaultKeeper doesn't send any information to other networked systems unless you ask it to: cloud sync and shared
folders write encrypted files to a folder you choose, the breach check sends the first 5 characters of password
hashes to Have I Been Pwned, and Check for updates asks GitHub for the latest release. See [PRIVACY.md](PRIVACY.md).

## Third-party components

KeePassLib (GPL v2 or later), the Windows App SDK, Yubico.YubiKey (Apache 2.0), System.Formats.Cbor, SkiaSharp and
Microsoft.Data.Sqlite (MIT), and the EFF large word list (CC BY 3.0 US). See [LICENSE](LICENSE) and the project file.
