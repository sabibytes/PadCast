# PadCast

PadCast turns a Windows PC into an **AirPlay receiver**. On your iPad, open Screen Mirroring and pick PadCast, and your screen and sound show up on the PC.

PadCast is a C# / WPF app around [UxPlay](https://github.com/FDH2/UxPlay), an open-source AirPlay server. UxPlay handles the AirPlay protocol and video decoding. PadCast gives it a proper Windows UI: one-click start/stop, quality presets, live connection status, video embedded in the app window, MP4 recording, a clean view for OBS, and firewall setup.

```
iPad ──AirPlay (Wi-Fi or Ethernet)──► uxplay.exe ──video window──► embedded in PadCast
                                          │  └── stdout log ──────► status + log panel
                                          └── optional: MP4 recording / RTP to OBS
```

## Download

**[⬇ Download the latest release](https://github.com/sabibytes/PadCast/releases/latest)** and pick `PadCast-<version>-win-x64.zip`.

1. Unzip it anywhere and start `PadCast\PadCast.exe`. Nothing else to install.
   If SmartScreen warns you, click *More info → Run anyway*. PadCast is a free hobby project and isn't code-signed.
2. Press **Start**. The first time, PadCast asks to add a Windows Firewall rule. Say yes.

Requirements: Windows 10 or 11 (64-bit), and the iPad and PC on the same network with the PC's network set to **Private**, not Public.

## Building it yourself

The release zip is built by GitHub Actions (`.github/workflows/build.yml`):

1. `ci/build-uxplay.sh` builds UxPlay in MSYS2 at a pinned commit, with PadCast's one-line log patch.
2. `ci/bundle-uxplay.sh` copies `uxplay.exe` plus only the GStreamer plugins and DLLs it needs.
3. `ci/Test-Bundle.ps1` checks that bundle on Windows with MSYS2 removed from PATH: every required element must load and `uxplay.exe` must start.
4. PadCast is published as a self-contained single `PadCast.exe` and zipped together with the bundle.

Every push builds the zip as a workflow artifact. Pushing a tag like `v0.2.0` also publishes a GitHub Release:

```bash
git tag v0.2.0
git push origin v0.2.0
```

For development on your own PC without the bundle, install UxPlay through MSYS2 and run PadCast from source. PadCast finds `C:\msys64\ucrt64\bin\uxplay.exe` automatically:

```powershell
powershell -ExecutionPolicy Bypass -File .\setup\Install-UxPlay.ps1
dotnet run --project src\PadCast
```

## Use

1. Press **Start** (or F5).
2. On the iPad, swipe down from the top-right corner, tap **Screen Mirroring**, and pick **PadCast**.

| Key       | Action                                                       |
|-----------|--------------------------------------------------------------|
| F5        | Start / stop the receiver                                    |
| F11       | Clean view: borderless fullscreen with only the video (for OBS) |
| Esc       | Leave clean view                                             |
| Ctrl+L    | Show / hide the log                                          |

These keys work even after you click into the video.

### Quality presets

| Preset   | Request to the iPad        | Best for                              |
|----------|----------------------------|---------------------------------------|
| Standard | 1920×1080 H.264, 60 fps    | Any Wi-Fi, most compatible            |
| High     | 2560×1440 HEVC, 60 fps     | Good 5 GHz Wi-Fi or Ethernet (default) |
| Native   | 2732×2048 HEVC, 60 fps     | iPad Air 13" full resolution, Ethernet |
| Custom   | Your own values            | Experimenting                          |

AirPlay treats these as requests. The iPad has the final say on resolution, frame rate and bitrate.

### Wired connection

AirPlay doesn't run over the USB cable, but it does run over Ethernet. Plug a **USB-C Ethernet adapter** into the iPad and connect it to the same router or switch as the PC. That gives the most stable stream, especially with the Native preset.

### Recording

Tick **Record every session to MP4**. UxPlay saves the iPad's original H.264/HEVC stream plus audio without re-encoding, so quality is lossless relative to what the iPad sent. Files are named `PadCast_<date>_<time>.<n>.<format>.mp4`.

### OBS

- **Simple:** add a *Window Capture* of PadCast in OBS and press F11.
- **Direct:** tick *Send video straight to OBS (RTP)*, install the [obs-gstreamer](https://github.com/fzwoch/obs-gstreamer) plugin, add a *GStreamer Source* and paste the pipeline from **Copy OBS pipeline**. Video then doesn't show in PadCast; audio still plays on the PC.

## Troubleshooting

- **The iPad doesn't list PadCast:** use *Advanced → Allow through Windows Firewall*, make sure the network is *Private*, and check the router has no "AP/client isolation" turned on (common on guest Wi-Fi).
- **"UxPlay stopped unexpectedly":** read the log. Missing GStreamer plugins means you should re-download the release (or re-run the setup script if you use MSYS2). If the renderer crashes, choose *Direct3D 11* under Advanced.
- **The video opens in its own window:** turn on *Show video inside this window* under Advanced. Embedding moves UxPlay's window into PadCast. If your GPU driver doesn't like that, turn it off and use Alt+Enter in UxPlay's window for fullscreen.
- **DRM apps (Netflix, Disney+, …) are black:** Apple blocks these from mirroring on purpose.

## Project layout

```
src/PadCast.Core/      Settings, UxPlay command line + environment, log → status parsing (cross-platform, unit-tested)
src/PadCast/           WPF app: window, embedded video (HwndHost), process control, hotkeys, firewall
tests/                 xUnit tests for PadCast.Core
setup/                 Install-UxPlay.ps1 (UxPlay via MSYS2, for development)
ci/                    Release build: UxPlay build, bundling, bundle test, notices
.github/workflows/     GitHub Actions: tests, Windows bundle, releases
```

Settings are saved to `%APPDATA%\PadCast\settings.json`.

## License

PadCast is licensed under the [MIT License](LICENSE).

Release zips also contain UxPlay (GPL-3.0) and GStreamer/FFmpeg libraries from MSYS2 (mostly LGPL). These run as a separate program and keep their own licenses. Each release includes `THIRD-PARTY-NOTICES.txt` with the exact UxPlay commit, PadCast's patch, and the MSYS2 package versions, plus where to get their source code.

AirPlay is a trademark of Apple Inc. PadCast is not affiliated with or endorsed by Apple.
