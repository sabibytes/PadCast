<p align="center">
  <img src="docs/logo.svg" width="112" alt="PadCast logo">
</p>

<h1 align="center">PadCast</h1>

<p align="center">
  <b>Mirror your iPad or iPhone to your Windows PC — free, sharp and low-latency.</b><br>
  A free AirPlay receiver for Windows. No account, no watermark, no time limit.
</p>

<p align="center">
  <a href="https://github.com/sabibytes/PadCast/releases/latest"><img src="https://img.shields.io/github/v/release/sabibytes/PadCast?style=flat-square&color=5B8DEF&label=release" alt="Latest release"></a>
  <a href="https://github.com/sabibytes/PadCast/releases"><img src="https://img.shields.io/github/downloads/sabibytes/PadCast/total?style=flat-square&color=3DD68C" alt="Downloads"></a>
  <a href="https://github.com/sabibytes/PadCast/actions/workflows/build.yml"><img src="https://img.shields.io/github/actions/workflow/status/sabibytes/PadCast/build.yml?branch=main&style=flat-square&label=build" alt="Build status"></a>
  <img src="https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4?style=flat-square&logo=windows&logoColor=white" alt="Windows 10 | 11">
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-MIT-8C919E?style=flat-square" alt="MIT license"></a>
  <a href="https://www.youtube.com/channel/UCaa2mZRM2f2t6R8D_5FQnZw/join"><img src="https://img.shields.io/badge/support-YouTube%20membership-FF0000?style=flat-square&logo=youtube&logoColor=white" alt="Support PadCast with a YouTube channel membership"></a>
</p>

<p align="center">
  <a href="https://github.com/sabibytes/PadCast/releases/latest">
    <img src="https://img.shields.io/badge/%E2%AC%87%20%20Download%20for%20Windows-5B8DEF?style=for-the-badge" alt="Download for Windows" height="44">
  </a>
</p>

<p align="center">
  <img src="docs/screenshot.png" width="860" alt="PadCast window: receiver status, start button, volume and quality on the left, connect guide on the right">
</p>

---

## ✨ Features

|   |   |
|---|---|
| 📺 **Up to native resolution** | 1080p, 1440p or the full 2732×2048 of an iPad Air 13", at up to 60 fps (H.264 or HEVC) |
| ⚡ **Low-latency mode** | Never drops frames, good for gaming and live demos |
| 🔊 **Audio included** | iPad sound plays on your PC, with its own volume slider and mute |
| 🔴 **Recording** | Saves every session as MP4, straight from the iPad's stream with no re-encoding. A live timer and file size show while it records |
| 🎞️ **Recordings list** | Every video with a thumbnail, length and size, named like `2026-12-17 18-20 iPad Air.mp4`. Play, rename or delete in one click |
| ▶️ **Videos from apps** *(beta)* | Tap AirPlay in the YouTube app and the PC streams the video itself, in full quality |
| ✏️ **Draw on the picture** | Pen, highlighter and eraser right over the video, for explaining and teaching. Screenshots include it |
| 🎥 **Made for OBS** | Clean borderless view for window capture, or send video directly into OBS |
| 🪟 **Pop-out window** | Put the video in its own small window, pin it on top, pop it back in with one click |
| 📸 **Screenshots** | One click or shortcut saves a PNG of the video and copies it to the clipboard |
| ⌨️ **Your shortcuts** | Change every shortcut, use key combinations, even in the background (Stream Deck friendly) |
| 🎵 **Music mode** | Shows song, artist and cover art when the iPad plays music to your PC |
| 🔄 **Rotate & flip** | Turn or mirror the picture, live, without reconnecting |
| 📐 **Fits the picture** | The window takes the shape of what you mirror: iPad, turned iPad or upright iPhone |
| 🔌 **Wired option** | Use a USB-C Ethernet adapter on the iPad for the most stable stream |
| 🔒 **Only your devices** | A new iPad or iPhone has to be allowed before it can mirror to your PC, with a Windows notification when one asks |
| 🏷️ **Real device names** | Shows "iPad Air 13-inch (M3)" instead of "iPad15,5" |
| 📶 **Network check** | Tells you if your PC's Wi-Fi or cable is good enough for the quality you picked |
| 🔔 **Lives in the tray** | Icon next to the clock with the receiver state and quick actions. Can keep running when you close the window |
| ☕ **Stays awake** | Your PC doesn't turn off its screen or go to sleep while you're mirroring |
| 🧭 **Quick start guide** | The first time you open PadCast, it checks the firewall and network type, fixes them in one click, and watches your iPad connect |
| 📦 **Easy to install** | A small installer for your account only (no admin rights), or a zip to unzip and run. Everything it needs is included |
| ⬆️ **Updates in one click** | When there's a new version, **Update now** downloads it, checks it against the release's SHA-256 and restarts. Your settings stay |
| 🩹 **Help when something breaks** | If PadCast or the receiver crashes, it says so and opens a GitHub issue with the details filled in (names and IDs left out) |

## 🚀 Get started

1. **[Download the latest release](https://github.com/sabibytes/PadCast/releases/latest)** (`PadCast-<version>-setup-x64.exe`) and run it. It installs PadCast for your account only, with no admin rights, and adds it to the Start menu.
2. The **quick start guide** opens. It names your PC, checks Windows Firewall and your network type (and fixes them in one click), then starts the receiver.
3. On your iPad: swipe down from the **top-right corner** → **Screen Mirroring** → your PC's name. Click **Allow** in PadCast.

Or get it from the **Microsoft Store** (once it's listed there). The Store installs updates for you, and Windows trusts it right away.

Or with winget (once the package is published):

```powershell
winget install sabibytes.PadCast
```

> [!TIP]
> **No installer wanted?** Download `PadCast-<version>-win-x64.zip` instead. Right-click it → **Properties** → tick **Unblock** → **OK**, then unzip it anywhere and run `PadCast.exe`. Both versions update themselves.
>
> If Windows shows *"Windows protected your PC"*, click **More info → Run anyway**. PadCast isn't code-signed yet, so Windows doesn't know it. You only see this once.

> [!IMPORTANT]
> The iPad and PC must be on the **same network**, and the PC's network must be set to **Private** in Windows settings, not Public. The quick start guide checks this for you. Open it again in **Settings → About**.

**Uninstall:** Windows Settings → **Apps** → PadCast → **Uninstall**. Your settings stay in `%AppData%\PadCast` in case you come back; delete that folder to remove them too.

## ⌨️ Shortcuts

| Key | Action |
|:---:|---|
| <kbd>F5</kbd> | Start / stop the receiver |
| <kbd>F11</kbd> | Clean view: only the video, borderless fullscreen (great for OBS) |
| <kbd>Esc</kbd> | Leave clean view |
| <kbd>Ctrl</kbd> + <kbd>P</kbd> | Pop the video out into its own window / back in |
| <kbd>Ctrl</kbd> + <kbd>T</kbd> | Pop-out window: always on top on / off |
| <kbd>Ctrl</kbd> + <kbd>Shift</kbd> + <kbd>S</kbd> | Screenshot (saved to *Pictures\PadCast* and copied) |
| <kbd>Ctrl</kbd> + <kbd>M</kbd> | Mute / unmute |
| <kbd>Ctrl</kbd> + <kbd>↑</kbd> / <kbd>↓</kbd> | Volume up / down |
| <kbd>Ctrl</kbd> + <kbd>L</kbd> | Show / hide the log |
| <kbd>Ctrl</kbd> + <kbd>D</kbd> | Draw on the picture (<kbd>Esc</kbd> stops and clears) |

They also work after you click into the video. Scroll over the volume slider to adjust it.

**Change any of them** in ⚙️ *Settings → Keyboard shortcuts*: click a shortcut and press the new keys (combinations like <kbd>Ctrl</kbd> + <kbd>Alt</kbd> + <kbd>F13</kbd> work). Using a **Stream Deck** or macro keys? Turn on *Shortcuts work even when PadCast is in the background*.

## ⚙️ Settings

The sidebar only holds what you use while mirroring: start/stop, volume, quality and recording. The gear button opens Settings, sorted into pages: **General, Connection, Video, Audio, Recording & OBS, Keyboard shortcuts, Advanced** and **About**. Everything is **off unless you turn it on**, except the harmless ones:

| Setting | Default |
|---|---|
| Start PadCast with Windows | Off |
| Start the receiver when PadCast opens | Off |
| Show PadCast in the notification area | On |
| Keep running when the window is closed | Off |
| Tell me about new versions (checks GitHub once a day, **only installs when you click Update now**) | On |
| Connect / disconnect sound | On |
| Live stats above the video | Off |
| Videos from apps (YouTube, beta) | Off |
| Music mode (song + cover art) | On |
| Keep this PC awake while mirroring | On |
| Rotate / flip | None |

The log is hidden until you click **Log** at the bottom of the sidebar (`Ctrl+L`).

## 🎛️ Quality presets

| Preset | Asks the iPad for | Best for |
|---|---|---|
| **Standard** | 1920×1080 · H.264 · 60 fps | Any Wi-Fi, most compatible |
| **High** *(default)* | 2560×1440 · HEVC · 60 fps | Good 5 GHz Wi-Fi or Ethernet |
| **Native** | 2732×2048 · HEVC · 60 fps | Full iPad Air 13" resolution, Ethernet |
| **Custom** | Your own values | Experimenting |

AirPlay treats these as requests. The iPad has the final say on resolution, frame rate and bitrate.

## 🎥 Recording & streaming

**Record:** turn on *Record to MP4* in the sidebar. Files land in `Videos\PadCast`, named after the date, time and device (`2026-12-17 18-20 iPad Air.mp4`), at the exact quality the iPad sent. **Recordings** at the bottom of the sidebar lists them all with thumbnails: double-click to play, <kbd>F2</kbd> to rename, <kbd>Del</kbd> to move one to the Recycle Bin. While it records, a red **REC** pill above the video shows the time and file size; click it to open the folder. When a recording ends, PadCast tells you and shows the file.

Recording runs for the whole session. It can't be paused: UxPlay decides about recording when it starts, so turning it on or off takes effect at the next start.

**OBS, the easy way:** add a *Window Capture* of PadCast and press <kbd>F11</kbd>.

**OBS, direct:** turn on *Send video straight to OBS (RTP)*, install the [obs-gstreamer](https://github.com/fzwoch/obs-gstreamer) plugin, add a *GStreamer Source* and paste the pipeline from **Copy pipeline**.

## 🔒 Security & privacy

- **Only devices you allow.** The first time an iPad or iPhone connects, PadCast asks *Allow* or *Block*. Until you allow it, it can't mirror. Manage the list in **Settings → Connection**. Turning this off lets anyone on your network mirror to your PC.
- **PIN for the strongest lock.** A device list stops strangers and accidents, but a device ID can be faked by someone on the same network. A PIN can't: the iPad has to enter it once, and the pairing is cryptographic.
- **Private networks only.** The firewall rule PadCast adds only lets UxPlay in on networks Windows calls *Private* (or a work domain). On public Wi-Fi nobody can connect.
- **No accounts, no tracking.** Nothing is sent anywhere. The only thing PadCast asks the internet is GitHub's "latest release" page (turn it off in Settings), and it never downloads or installs anything by itself. Crash reports are only sent if you click *Report it* and then submit the issue yourself. With *Videos from apps* on, the PC downloads the video you sent from YouTube, as the iPad would.
- **Up to date UxPlay.** A monthly check opens an issue when UxPlay, the part that talks to the network, has new commits.

**Check a download.** Every release lists the SHA-256 of the installer and the zip, and has a signed build attestation for both:

```powershell
(Get-FileHash PadCast-1.0.0-setup-x64.exe).Hash
```
```bash
gh attestation verify PadCast-1.0.0-setup-x64.exe -R sabibytes/PadCast
```

The second command proves the file was built by this repository's GitHub Actions from the release tag, not changed afterwards. Found a security problem? See [SECURITY.md](SECURITY.md).

### Code signing policy

Free code signing provided by [SignPath.io](https://about.signpath.io), certificate by [SignPath Foundation](https://signpath.org) (once the project is approved; see [`docs/SIGNING.md`](docs/SIGNING.md)).

- Committers and reviewers: [sabibytes](https://github.com/sabibytes)
- Approvers: [sabibytes](https://github.com/sabibytes)

Only `PadCast.exe`, `uxplay.exe` and the installer, built by this repository's GitHub Actions, are signed.

**Privacy:** PadCast doesn't send information to other networked systems unless you ask it to. The only exceptions: if *Tell me about new versions* is on, it asks GitHub once a day for the latest release, and when you click **Update now** it downloads that release from GitHub. Mirroring stays on your local network.

## 🔌 Wired connection

AirPlay can't run over the USB cable, but it runs fine over Ethernet. Plug a **USB-C Ethernet adapter** into the iPad and connect it to the same router or switch as your PC. That's the most stable setup, especially for the Native preset.

## 🛠️ Troubleshooting

<details>
<summary><b>My iPad doesn't show PadCast</b></summary>

- Use *Advanced → Allow through Windows Firewall* in PadCast.
- Make sure the PC's network is set to **Private**, not Public.
- iPad and PC must be on the same network. Guest Wi-Fi often has "client isolation", which blocks devices from seeing each other.
- Two PCs running PadCast need different names (*Settings → Connection → Name on the iPad*). PadCast picks its own name per PC and warns you if it sees another receiver with the same one.
</details>

<details>
<summary><b>The picture stutters</b></summary>

Look at the line under *Quality* in the sidebar: it rates your PC's connection for the quality you picked. 2.4 GHz Wi-Fi and a weak signal are the usual causes. An Ethernet cable on the PC helps most, then 5 GHz Wi-Fi, then a lower quality. The check can't see the iPad's Wi-Fi, which matters just as much.
</details>

<details>
<summary><b>Reporting a bug</b></summary>

Open *Settings → About → Copy diagnostics* (or the diagnostics button in the log) and paste the result into a [new issue](https://github.com/sabibytes/PadCast/issues/new). It contains versions, network type, settings and the recent log, with your PIN, device IDs, names and addresses taken out.
</details>

<details>
<summary><b>"UxPlay stopped unexpectedly"</b></summary>

Read the log at the bottom of the window. If plugins are missing, re-download the release. If the video renderer crashes, choose *Direct3D 11* under *Advanced*.
</details>

<details>
<summary><b>The video opens in its own window</b></summary>

Turn on *Show video inside this window* under *Advanced*. If your graphics driver doesn't like embedding, turn it off and press <kbd>Alt</kbd> + <kbd>Enter</kbd> in the video window for fullscreen.
</details>

<details>
<summary><b>Netflix, Disney+ and other streaming apps are black</b></summary>

Apple blocks DRM-protected video from screen mirroring on purpose. Games, apps, photos and YouTube work.
</details>

## 🧑‍💻 For developers

<details>
<summary><b>How it works</b></summary>

PadCast is a C# / WPF app around [UxPlay](https://github.com/FDH2/UxPlay), an open-source AirPlay server. UxPlay handles the AirPlay protocol and decoding. PadCast runs it in the background and adds the Windows UI: live status, video embedded in the window, per-app volume, quality presets, recording, OBS output and firewall setup.

```
iPad ──AirPlay (Wi-Fi or Ethernet)──► uxplay.exe ──video window──► embedded in PadCast
                                          │  └── log output ──────► status + log panel
                                          └── optional: MP4 recording / RTP to OBS
```
</details>

<details>
<summary><b>Building and releasing</b></summary>

Releases are built by GitHub Actions (`.github/workflows/build.yml`):

1. `ci/build-uxplay.sh` builds UxPlay in MSYS2 at a pinned commit, with PadCast's one-line log patch.
2. `ci/bundle-uxplay.sh` copies `uxplay.exe` plus only the GStreamer plugins and DLLs it needs.
3. `ci/Test-Bundle.ps1` tests that bundle on Windows without MSYS2: every required element must load and `uxplay.exe` must start.
4. PadCast is published as a self-contained `PadCast.exe` and zipped together with the bundle.
5. `ci/installer/PadCast.iss` (Inno Setup) turns the same folder into a per-user installer. The workflow installs and uninstalls it to test it.
6. `ci/New-WingetManifest.ps1` writes the winget manifest files (artifact `winget-manifest`), ready for a pull request to [microsoft/winget-pkgs](https://github.com/microsoft/winget-pkgs).
7. `ci/store/New-StorePackage.ps1` packs the same folder as an MSIX for the Microsoft Store (artifact `PadCast-<version>-store-x64.msix`), and `ci/store/Test-StorePackage.ps1` installs, starts and removes it. See [`docs/STORE.md`](docs/STORE.md).
8. Code signing through SignPath runs once it's set up; see [`docs/SIGNING.md`](docs/SIGNING.md).

Every push builds the zip, the installer and the Store package as workflow artifacts. Pushing a tag publishes a release:

```bash
git tag v0.3.0
git push origin v0.3.0
```

**Release notes / "What's new":** write `whats-new/<version>.md` before tagging (screenshots go in `whats-new/images/`). The app shows it once after the update, and the workflow uses it as the GitHub release text. See [`whats-new/README.md`](whats-new/README.md).

For development, install UxPlay through MSYS2 and run from source. PadCast finds `C:\msys64\ucrt64\bin\uxplay.exe` automatically:

```powershell
powershell -ExecutionPolicy Bypass -File .\setup\Install-UxPlay.ps1
dotnet run --project src\PadCast
```
</details>

<details>
<summary><b>Project layout</b></summary>

```
src/PadCast.Core/      Settings, UxPlay command line, status/stats/song parsing, hotkeys, Markdown (unit-tested)
src/PadCast/           WPF app: UI, embedded + pop-out video, process control, volume, hotkeys, settings
whats-new/             "What's new" notes per version (shown in the app and used as release text)
tests/                 xUnit tests for PadCast.Core
setup/                 Install-UxPlay.ps1 (UxPlay via MSYS2, for development)
ci/                    Release build: UxPlay build, bundling, bundle test, notices, installer, winget manifest, Store package
.github/workflows/     GitHub Actions: tests, Windows bundle, releases
```

Settings are saved to `%APPDATA%\PadCast\settings.json`.
</details>

## ❤️ Support

PadCast is free and stays free. If it's useful to you, you can support it with a
**[membership on the wh1zze YouTube channel](https://www.youtube.com/channel/UCaa2mZRM2f2t6R8D_5FQnZw/join)**.
Starring the repo and reporting bugs helps too!

## 📄 License

PadCast is licensed under the [MIT License](LICENSE).

Release zips also contain [UxPlay](https://github.com/FDH2/UxPlay) (GPL-3.0) and GStreamer/FFmpeg libraries from MSYS2 (mostly LGPL). They run as a separate program and keep their own licenses. Each release includes `THIRD-PARTY-NOTICES.txt` with the exact versions and where to get their source code.

<sub>AirPlay, iPad and iPhone are trademarks of Apple Inc. PadCast is not affiliated with or endorsed by Apple. Big thanks to the UxPlay developers, who did the hard part.</sub>
