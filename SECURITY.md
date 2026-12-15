# Security

## Reporting a problem

Please **don't open a public issue** for a security problem. Use GitHub's private
[**Report a vulnerability**](https://github.com/sabibytes/PadCast/security/advisories/new) form instead.
You'll get an answer within a week.

Problems in UxPlay itself (the AirPlay server PadCast bundles) are best reported to
[UxPlay](https://github.com/FDH2/UxPlay) as well, so every UxPlay user gets the fix.

## What PadCast does to stay safe

- New devices have to be allowed before they can mirror (Settings → Connection). PadCast patches UxPlay so a
  client that sends no device ID is refused too when this is on.
- An optional PIN gives cryptographic pairing; a device ID alone can be faked on the same network.
- The firewall rule only covers `uxplay.exe` on Private networks.
- UxPlay is started with a fixed argument list, never through a shell.
- The update check only reads GitHub's latest-release information over HTTPS and only opens links to this
  repository's releases. Nothing is downloaded or installed automatically.
- Releases list a SHA-256 checksum and carry a signed build attestation
  (`gh attestation verify <zip> -R sabibytes/PadCast`).
- CI runs with read-only permissions except the release job, uses GitHub Actions pinned to commit SHAs
  (kept current by Dependabot), and a monthly workflow reports new UxPlay commits.

## Supported versions

Only the latest release gets fixes. PadCast tells you when a new one is out.
