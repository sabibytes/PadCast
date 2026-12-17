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
mkdir -p "$out/bin" "$out/lib/gstreamer-1.0" "$out/lib/gio/modules" "$out/libexec/gstreamer-1.0" "$out/licenses"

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
    # Videos from apps (-hls): playbin downloads YouTube's HLS stream over HTTPS.
    soup                # souphttpsrc (loads libsoup-3.0 at run time, copied below)
    adaptivedemux2      # hlsdemux2 (playbin3)
    hls                 # hlsdemux (playbin2, "-hls 2")
    mpegtsdemux         # tsdemux, for .ts segments
)
optional=(
    d3d12 wasapi2 directsound mediafoundation rtpmanager debugutilsbad
    videotestsrc audiotestsrc videorate audiorate
    id3demux subparse   # tags and subtitles some HLS streams carry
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

# souphttpsrc opens libsoup by name at run time, so ldd can't see it: copy it next to uxplay.exe.
soup=$(ls "$prefix"/bin/libsoup-3.0-*.dll 2>/dev/null | head -n 1 || true)
if [ -z "$soup" ]; then echo "ERROR: libsoup-3.0 is missing (install mingw-w64-ucrt-x86_64-libsoup3)" >&2; exit 1; fi
cp "$soup" "$out/bin/"

# HTTPS needs a GIO TLS module (glib-networking). PadCast points GIO_MODULE_DIR at lib/gio/modules.
tls=$(ls "$prefix"/lib/gio/modules/libgio{gnutls,openssl}.dll 2>/dev/null || true)
if [ -z "$tls" ]; then echo "ERROR: no GIO TLS module (install mingw-w64-ucrt-x86_64-glib-networking)" >&2; exit 1; fi
cp $tls "$out/lib/gio/modules/"

# Copy every DLL from the MSYS2 prefix that any of our files depends on (ldd lists the full tree).
deps=$(for f in "$out"/bin/*.exe "$out"/bin/libsoup-*.dll "$out"/libexec/gstreamer-1.0/*.exe "$out"/lib/gstreamer-1.0/*.dll \
                "$out"/lib/gio/modules/*.dll; do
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
