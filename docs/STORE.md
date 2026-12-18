# PadCast in the Microsoft Store

The Store version is the same app as the zip and the installer, packed as an `.msix`. Every build makes
one (`PadCast-<version>-store-x64.msix`, an artifact of the **Build** workflow), installs it on the build
machine, starts PadCast from it and removes it again.

## What's different in the Store version

| | Zip / installer | Store |
|---|---|---|
| Signature | SignPath (once approved) | Microsoft signs it: no SmartScreen warning |
| Updates | **Update now** in PadCast | The Store installs them; Settings shows *Open the Store* |
| Firewall rule | PadCast asks once (admin prompt) | Comes with the package, private and work networks only |
| Start with Windows | Switch in PadCast's Settings | Switched in Windows Settings → Apps → Startup (Settings has a button) |
| Settings and logs | `%LocalAppData%\PadCast` | The same path, which Windows keeps inside the package's own folder |

PadCast notices by itself which version it is (`Services/AppPackage.cs`).

## One-time setup in Partner Center

1. **Developer account.** Go to <https://storedeveloper.microsoft.com> and sign up as an *individual*.
   For individuals it should be free; Microsoft checks your ID. If you're under 18, a parent or guardian
   has to open the account.
2. **Reserve the name.** Partner Center → *Apps and games* → *New product* → *MSIX or PWA app* →
   name **PadCast**. If it's taken, try *PadCast for iPad* or similar.
3. **Copy the identity.** *Product management* → *Product identity*. Note these three lines:
   - `Package/Identity/Name` (like `12345YourName.PadCast`)
   - `Package/Identity/Publisher` (like `CN=1A2B3C4D-…`)
   - `Package/Properties/PublisherDisplayName`
4. **Give them to the build.** GitHub → PadCast → *Settings* → *Secrets and variables* → *Actions* →
   *Variables* → *New repository variable*, three times:
   `STORE_IDENTITY_NAME`, `STORE_PUBLISHER`, `STORE_PUBLISHER_DISPLAY_NAME`.
   (They aren't secret; anyone could read them from the published package.)

From then on, every build's `.msix` has the real identity.

## Each release

1. Tag the release as usual. When the build is done, open the run on GitHub → *Artifacts* →
   download `PadCast-<version>-store-x64.msix` (it comes as a zip; unzip it).
2. Partner Center → PadCast → *Start your submission* (or *Update* for later versions).
3. **Packages:** upload the `.msix`.
4. **Pricing and availability:** free or a price, which markets.
5. **Properties:** category *Utilities & tools*. Privacy policy: `https://wh1zze.com/privacy`.
6. **Age ratings:** fill in the questionnaire (no user content, no purchases).
7. **Store listing:** description, at least one screenshot (1366×768 or larger), and keywords.
   Don't put "AirPlay" in the app's name; in the description, add
   *"AirPlay is a trademark of Apple Inc. PadCast is not affiliated with Apple."*
8. **Submission options → restricted capabilities:** PadCast uses `runFullTrust`, which every desktop app
   needs. Reason to give: *"PadCast is a desktop (WPF) app. It starts the bundled UxPlay receiver as a
   separate process."*
9. Submit. Certification usually takes one to three days.

## Store listing text (a starting point)

> **Mirror your iPad or iPhone to your PC.** PadCast turns your Windows PC into an AirPlay screen: open
> Screen Mirroring on your iPad, pick your PC, and it appears in a window with sound.
>
> - Up to native resolution, 60 fps, with a low-latency mode for games and demos
> - Record to MP4 without re-encoding, with a list of all your recordings
> - Draw on the picture with a pen or highlighter
> - Screenshots, pop-out window, clean view for OBS
> - Only devices you allow can connect
>
> Free and open source (GPL-3.0): <https://github.com/sabibytes/PadCast>
>
> AirPlay is a trademark of Apple Inc. PadCast is not affiliated with Apple.
