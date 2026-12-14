# PadCast

PadCast turns a Windows PC into an **AirPlay receiver**. On your iPad, open Screen Mirroring and pick PadCast, and your screen and sound show up on the PC.

PadCast is a C# / WPF app around [UxPlay](https://github.com/FDH2/UxPlay), an open-source AirPlay server. UxPlay handles the AirPlay protocol and video decoding. PadCast gives it a proper Windows UI: one-click start/stop, quality presets, live connection status, video embedded in the app window, MP4 recording, a clean view for OBS, and firewall setup.

```
iPad ──AirPlay (Wi-Fi or Ethernet)──► uxplay.exe ──video window──► embedded in PadCast
                                          │  └── stdout log ──────► status + log panel
                                          └── optional: MP4 recording / RTP to OBS
```

## Requirements

- Windows 10 or 11, 64-bit
- [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0) to run the app, or the .NET 8 SDK to build it
- iPad and PC on the same network, with the PC's network set to **Private**, not Public

## Setup (once)

**1. Install UxPlay.** This installs MSYS2, GStreamer and the compiler, then builds UxPlay. It takes about 10–20 minutes the first time:

```powershell
powershell -ExecutionPolicy Bypass -File .\setup\Install-UxPlay.ps1
```

Run it again any time to update UxPlay. The script also offers to add the Windows Firewall rule.

**2. Build PadCast:**

```powershell
dotnet publish src\PadCast -c Release -r win-x64 --self-contained false -o publish
```

Then start `publish\PadCast.exe`. You can also open `PadCast.sln` in Visual Studio or Rider and press Run.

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
- **"UxPlay stopped unexpectedly":** read the log. Missing GStreamer plugins means you should re-run the setup script. If the renderer crashes, choose *Direct3D 11* under Advanced.
- **The video opens in its own window:** turn on *Show video inside this window* under Advanced. Embedding moves UxPlay's window into PadCast. If your GPU driver doesn't like that, turn it off and use Alt+Enter in UxPlay's window for fullscreen.
- **DRM apps (Netflix, Disney+, …) are black:** Apple blocks these from mirroring on purpose.

## Project layout

```
src/PadCast.Core/      Settings, UxPlay command line, log → status parsing (cross-platform, unit-tested)
src/PadCast/           WPF app: window, embedded video (HwndHost), process control, hotkeys, firewall
tests/                 xUnit tests for PadCast.Core
setup/                 Install-UxPlay.ps1
```

Settings are saved to `%APPDATA%\PadCast\settings.json`.

## License note

UxPlay is GPL-3.0. PadCast runs `uxplay.exe` as a separate program and doesn't include or link its code. If you ever distribute a bundle that includes `uxplay.exe`, the GPL applies to that copy of UxPlay. AirPlay is a trademark of Apple Inc. This project isn't affiliated with Apple.
