"""Renders the Store package's tile and icon images from docs/icon/padcast.svg.
Run from the repository root:  python3 ci/store/make-assets.py   (needs rsvg-convert and Pillow).
The PNGs are committed, so CI doesn't need either tool."""
import os, subprocess, sys, tempfile
from PIL import Image

SVG = "docs/icon/padcast.svg"
OUT = "ci/store/Assets"

def render(px):
    with tempfile.NamedTemporaryFile(suffix=".png", delete=False) as f:
        path = f.name
    subprocess.run(["rsvg-convert", "-w", str(px), "-h", str(px), SVG, "-o", path], check=True)
    img = Image.open(path).convert("RGBA")
    os.unlink(path)
    return img

def place(w, h, icon_px, name):
    """The icon centred on a transparent canvas: Windows draws the tile colour behind it."""
    canvas = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    icon = render(icon_px)
    canvas.alpha_composite(icon, ((w - icon_px) // 2, (h - icon_px) // 2))
    canvas.save(os.path.join(OUT, name))

os.makedirs(OUT, exist_ok=True)
for scale in (100, 200):
    k = scale / 100
    place(int(150 * k), int(150 * k), int(100 * k), f"Square150x150Logo.scale-{scale}.png")
    place(int(310 * k), int(150 * k), int(100 * k), f"Wide310x150Logo.scale-{scale}.png")
    place(int(44 * k), int(44 * k), int(40 * k), f"Square44x44Logo.scale-{scale}.png")
    place(int(50 * k), int(50 * k), int(50 * k), f"StoreLogo.scale-{scale}.png")
# Taskbar and Start list icons at exact sizes; "unplated" means no coloured square behind them.
for size in (16, 24, 32, 48, 256):
    place(size, size, size, f"Square44x44Logo.targetsize-{size}.png")
    place(size, size, size, f"Square44x44Logo.targetsize-{size}_altform-unplated.png")
print("written to", OUT)
