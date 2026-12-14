#!/usr/bin/env bash
# Copies uxplay.exe plus exactly the GStreamer plugins and DLLs it needs into a
# self-contained folder that works on a PC without MSYS2:
#
#   <out>/bin/uxplay.exe + all DLLs
#   <out>/lib/gstreamer-1.0/*.dll          (plugins)
#   <out>/libexec/gstreamer-1.0/gst-plugin-scanner.exe
#   <out>/licenses/...
#
# Usage: bundle-uxplay.sh <uxplay-build-dir> <out>
set -euo pipefail

build="$1"
out="$2"
prefix="${MINGW_PREFIX:-/ucrt64}"
plugsrc="$prefix/lib/gstreamer-1.0"

rm -rf "$out"
mkdir -p "$out/bin" "$out/lib/gstreamer-1.0" "$out/libexec/gstreamer-1.0" "$out/licenses"

cp "$build/uxplay.exe" "$out/bin/"
cp "$prefix/libexec/gstreamer-1.0/gst-plugin-scanner.exe" "$out/libexec/gstreamer-1.0/"

# Plugins UxPlay's pipelines use (checked against UxPlay 1.74's renderers).
required=(
    coreelements        # queue, filesink, ...
    app                 # appsrc
    typefindfunctions
    playback            # decodebin
    audioconvert audioresample volume
    videoconvertscale   # videoconvert + videoscale
    videofilter         # videoflip
    autodetect          # autovideosink, autoaudiosink
    audioparsers        # aacparse
    videoparsersbad     # h264parse, h265parse
    libav               # avdec_aac, avdec_alac, avdec_h264, avdec_h265
    d3d11               # d3d11videosink + hardware decoders
    wasapi              # wasapisink
    isomp4              # mp4mux (recording)
    rtp udp             # -vrtp output for OBS
    level imagefreeze jpeg pango   # audio-only / cover art view
)
optional=(
    d3d12 wasapi2 directsound mediafoundation rtpmanager debugutilsbad
    videotestsrc audiotestsrc videorate audiorate
)

for p in "${required[@]}"; do
    f="$plugsrc/libgst$p.dll"
    if [ ! -f "$f" ]; then echo "ERROR: required plugin $f is missing" >&2; exit 1; fi
    cp "$f" "$out/lib/gstreamer-1.0/"
done
for p in "${optional[@]}"; do
    f="$plugsrc/libgst$p.dll"
    if [ -f "$f" ]; then cp "$f" "$out/lib/gstreamer-1.0/"; else echo "note: optional plugin $p not available"; fi
done

# Copy every DLL from the MSYS2 prefix that any of our files depends on (ldd lists the full tree).
deps=$(for f in "$out"/bin/*.exe "$out"/libexec/gstreamer-1.0/*.exe "$out"/lib/gstreamer-1.0/*.dll; do
           ldd "$f" | awk -v p="$prefix/" 'index($3, p) == 1 { print $3 }'
       done | sort -u)
for d in $deps; do
    cp -n "$d" "$out/bin/"
done

# Licenses and exact versions, for the GPL/LGPL source offer.
cp "$build/../LICENSE" "$out/licenses/UxPlay-LICENSE.txt"
cp "$build/uxplay-commit.txt" "$build/padcast.patch" "$out/licenses/"
pacman -Q > "$out/licenses/msys2-packages.txt"

echo "Bundle: $(ls "$out/bin" | wc -l) files in bin, $(ls "$out/lib/gstreamer-1.0" | wc -l) plugins, $(du -sh "$out" | cut -f1) total"
