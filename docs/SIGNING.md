# Code signing with SignPath

PadCast's releases can be signed for free through the [SignPath Foundation](https://signpath.org), which
gives open source projects a code signing certificate. Signed downloads show **sabibytes / SignPath
Foundation** as the publisher. Windows SmartScreen also stops warning once the certificate has built up
a reputation.

The build workflow already has the signing steps. **They stay off until the steps below are done**, so
builds work the same as before.

## What gets signed

| File | Why |
|---|---|
| `PadCast.exe` | The app |
| `uxplay\bin\uxplay.exe` | The receiver, built from source in the same workflow |
| `PadCast-<version>-setup-x64.exe` | The installer |

The GStreamer DLLs are left as they are. They come prebuilt from MSYS2, and SignPath only signs what this
repository builds.

Tags (`v*`) use the `release-signing` policy: a person approves each request on signpath.io. Every other
build uses `test-signing`, which signs with a test certificate that Windows doesn't trust. It only proves
that the steps work.

## 1. Apply

1. Read the [conditions](https://signpath.org/terms). In short: OSI license (MIT ✔), the project is
   already released (✔), the binaries are built on GitHub Actions from this repository (✔), and the
   README has a code signing policy (see below).
2. Turn on two-factor authentication for your GitHub account, if it isn't on already.
3. Apply at <https://signpath.org/apply> with:
   - Repository: `https://github.com/sabibytes/PadCast`
   - Project name: PadCast
   - Build system: GitHub Actions, `.github/workflows/build.yml`
4. Paste the **Code signing policy** section below into the README, under *Security & privacy*.

SignPath reviews the application by hand, which can take a few weeks.

## 2. Set up the project on signpath.io

Once you're approved, SignPath creates an organization for you. In it:

1. **Project** with the slug `PadCast`. Link it to the repository and add the GitHub Actions *trusted
   build system*.
2. **Artifact configurations** (Project → Artifact configurations → Add). Copy both in as they are.

   Slug `app`:

   ```xml
   <?xml version="1.0" encoding="utf-8"?>
   <artifact-configuration xmlns="http://signpath.io/artifact-configuration/v1">
     <zip-file>
       <pe-file path="PadCast.exe">
         <authenticode-sign/>
       </pe-file>
       <pe-file path="uxplay/bin/uxplay.exe">
         <authenticode-sign/>
       </pe-file>
     </zip-file>
   </artifact-configuration>
   ```

   Slug `installer`:

   ```xml
   <?xml version="1.0" encoding="utf-8"?>
   <artifact-configuration xmlns="http://signpath.io/artifact-configuration/v1">
     <zip-file>
       <pe-file path="PadCast-*-setup-x64.exe">
         <authenticode-sign/>
       </pe-file>
     </zip-file>
   </artifact-configuration>
   ```

3. **Signing policies** `test-signing` and `release-signing`. SignPath usually sets these up. Make
   yourself the approver of `release-signing`.
4. Create a **CI user** and copy its API token.

## 3. Connect the repository

On GitHub: **Settings → Secrets and variables → Actions**.

- **Secrets** tab → *New repository secret* → `SIGNPATH_API_TOKEN` = the CI user's API token.
- **Variables** tab → *New repository variable* → `SIGNPATH_ORGANIZATION_ID` = your organization ID (shown
  on signpath.io under *Organization*).

The next build signs. Run **Actions → Build → Run workflow** on `main` to check it. The *Use the signed
programs* step prints each file's signature. Test-signed files show `UnknownError`, because the test
certificate isn't trusted. That's expected.

For a release, push the tag as usual. The build waits (up to an hour) until you approve the signing request
on signpath.io, and only publishes once the signatures are valid.

## Code signing policy (for the README)

```markdown
### Code signing policy

Free code signing provided by [SignPath.io](https://about.signpath.io), certificate by
[SignPath Foundation](https://signpath.org).

- Committers and reviewers: [sabibytes](https://github.com/sabibytes)
- Approvers: [sabibytes](https://github.com/sabibytes)

Only `PadCast.exe`, `uxplay.exe` and the installer, built by this repository's GitHub Actions, are signed.

**Privacy:** PadCast doesn't send information to other networked systems unless you ask it to. The only
exceptions: if *Tell me about new versions* is on, it asks GitHub once a day for the latest release, and
when you click **Update now** it downloads that release from GitHub. Mirroring stays on your local network.
```
