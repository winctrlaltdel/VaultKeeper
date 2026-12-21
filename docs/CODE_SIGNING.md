# Code signing with SignPath

Until VaultKeeper is code-signed, Windows SmartScreen warns about the installer ("Windows protected your PC").
SignPath Foundation signs open-source projects for free. Their certificate is issued to SignPath Foundation, and
signing only happens for files built from this repository by GitHub Actions, so anyone can check where a signed
file came from.

## What's already in the repository

- `.github/workflows/release.yml` builds VaultKeeper on GitHub's Windows machines, runs the self-tests, signs
  `VaultKeeper.exe`, builds the installer, signs the installer, and uploads the files with `SHA256SUMS.txt`.
  Until the SignPath settings below exist, it skips the two signing steps and uploads unsigned files, so you can try
  it right away: **Actions → Release build → Run workflow**.
- `.signpath/app.xml` and `.signpath/installer.xml` are the two artifact configurations SignPath needs.

## Steps (one time)

1. **Apply.** Go to signpath.org and apply for the open-source program with the GitHub repository. They check that
   the project is open source (GPL here), maintained and released. Approval can take a few weeks.
2. **Connect GitHub.** In SignPath, add the predefined **GitHub.com** trusted build system to your organization and
   link it to the VaultKeeper project. Install the **SignPath GitHub App** on the repository.
3. **Artifact configurations.** In the SignPath project, create two artifact configurations with the slugs `app`
   and `installer`, and paste in the contents of `.signpath/app.xml` and `.signpath/installer.xml`.
4. **Signing policy.** Note the slug of the signing policy SignPath sets up (usually `release-signing`).
5. **API token.** Create an API token for a SignPath user that may submit signing requests for that policy.
6. **GitHub settings.** In the repository, open **Settings → Secrets and variables → Actions** and add:
   - Secret `SIGNPATH_API_TOKEN`: the API token.
   - Variables `SIGNPATH_ORGANIZATION_ID`, `SIGNPATH_PROJECT_SLUG` (for example `VaultKeeper`) and
     `SIGNPATH_SIGNING_POLICY_SLUG` (for example `release-signing`).

## Each release

Push a tag such as `v1.0.1` (or run the workflow by hand). When it finishes, download **release-files** from the
run and attach the signed installer, the Chrome/Edge zip and `SHA256SUMS.txt` to the GitHub release, together with
the Mozilla-signed Firefox `.xpi`. SignPath may ask you to approve each signing request first, depending on the
signing policy.

`release.bat` keeps working for local test builds; those stay unsigned.
