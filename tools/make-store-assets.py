#!/usr/bin/env python3
"""Generates the MSIX logos in packaging/Assets from the same drawing as the app icon
(tools/make-icon.py), so the Store listing, Start menu and taskbar match the exe's icon.
Standard library only, deterministic output.

Files (names and qualifiers as Windows resolves them through resources.pri, which
tools/package-msix.ps1 builds):
  StoreLogo, Square44x44Logo, Square71x71Logo, Square150x150Logo, Square310x310Logo,
  Wide310x150Logo at several scale-N sizes, plus Square44x44Logo.targetsize-N and
  targetsize-N_altform-unplated (taskbar, Start list, Explorer) at the sizes Windows asks for.

Usage: python3 tools/make-store-assets.py [output-folder]
"""
import importlib.util
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
_spec = importlib.util.spec_from_file_location("make_icon", os.path.join(HERE, "make-icon.py"))
icon = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(icon)

# (name, width, height, icon share of the shorter side, scales)
LOGOS = [
    ("StoreLogo", 50, 50, 1.0, [100, 125, 150, 200, 400]),
    ("Square44x44Logo", 44, 44, 1.0, [100, 125, 150, 200, 400]),
    ("Square71x71Logo", 71, 71, 0.66, [100, 200]),
    ("Square150x150Logo", 150, 150, 0.5, [100, 200]),
    ("Square310x310Logo", 310, 310, 0.5, [100, 200]),
    ("Wide310x150Logo", 310, 150, 0.5, [100, 200]),
]
TARGET_SIZES = [16, 20, 24, 30, 32, 36, 40, 48, 60, 64, 72, 80, 96, 256]

_cache = {}


def rendered(size):
    if size not in _cache:
        _cache[size] = icon.render(size)
    return _cache[size]


def canvas(width, height, share):
    """The icon centred on a transparent width x height canvas."""
    size = max(1, round(min(width, height) * share))
    art = rendered(size)
    left, top = (width - size) // 2, (height - size) // 2
    rows = [[(0, 0, 0, 0)] * width for _ in range(height)]
    for y in range(size):
        rows[top + y][left:left + size] = art[y]
    return rows


def write(folder, name, rows):
    with open(os.path.join(folder, name), "wb") as f:
        f.write(icon.png_bytes_rect(rows))


def main():
    root = os.path.dirname(HERE)
    out = sys.argv[1] if len(sys.argv) > 1 else os.path.join(root, "packaging", "Assets")
    os.makedirs(out, exist_ok=True)
    count = 0
    for name, width, height, share, scales in LOGOS:
        for scale in scales:
            w, h = round(width * scale / 100), round(height * scale / 100)
            write(out, "%s.scale-%d.png" % (name, scale), canvas(w, h, share))
            count += 1
    for size in TARGET_SIZES:
        rows = rendered(size)
        write(out, "Square44x44Logo.targetsize-%d.png" % size, rows)
        write(out, "Square44x44Logo.targetsize-%d_altform-unplated.png" % size, rows)
        write(out, "Square44x44Logo.targetsize-%d_altform-lightunplated.png" % size, rows)
        count += 3
    print("wrote", count, "files to", out)


if __name__ == "__main__":
    main()
