#!/usr/bin/env python3
"""Generates src/CrispShot/Assets/app.ico: a rounded square with a blue-to-violet gradient and
white viewfinder corner marks. Standard library only, deterministic output.

Frames 16-64 px are classic 32-bit DIBs (what tray icons and every Windows version read best);
the 256 px frame is PNG-compressed, as Windows expects. Geometry is snapped to whole pixels per
size so small frames stay crisp, then anti-aliased with 4x4 supersampling.

Usage: python3 tools/make-icon.py [output.ico] [--preview preview.png]
"""
import os
import struct
import sys
import zlib

SIZES = [16, 20, 24, 32, 40, 48, 64, 256]
TOP_LEFT = (0x25, 0x7B, 0xFF)      # blue
BOTTOM_RIGHT = (0x8E, 0x4E, 0xF0)  # violet
SAMPLES = 4


def geometry(s):
    """Shape parameters in pixels for an s x s frame."""
    margin = 0 if s < 32 else round(s * 0.03)
    radius = s * 0.22
    inset = round(s * 0.25)
    stroke = max(1, round(s * 0.085))
    arm = max(2, round(s * 0.2))
    return margin, radius, inset, stroke, arm


def inside_rounded(x, y, s, margin, radius):
    lo, hi = margin, s - margin
    if x < lo or x > hi or y < lo or y > hi:
        return False
    cx = min(max(x, lo + radius), hi - radius)
    cy = min(max(y, lo + radius), hi - radius)
    return (x - cx) ** 2 + (y - cy) ** 2 <= radius ** 2


def marks(s, inset, stroke, arm):
    """Axis-aligned rectangles (x0, y0, x1, y1) forming four L-shaped corner brackets."""
    a, b = inset, s - inset
    rects = []
    for corner_x, dx in ((a, 1), (b, -1)):
        for corner_y, dy in ((a, 1), (b, -1)):
            x0, x1 = sorted((corner_x, corner_x + dx * arm))
            y0, y1 = sorted((corner_y, corner_y + dy * stroke))
            rects.append((x0, y0, x1, y1))  # horizontal arm
            x0, x1 = sorted((corner_x, corner_x + dx * stroke))
            y0, y1 = sorted((corner_y, corner_y + dy * arm))
            rects.append((x0, y0, x1, y1))  # vertical arm
    return rects


def render(s):
    """Returns rows of (r, g, b, a) tuples, top-down."""
    margin, radius, inset, stroke, arm = geometry(s)
    rects = marks(s, inset, stroke, arm)
    rows = []
    n = SAMPLES
    for py in range(s):
        row = []
        for px in range(s):
            shape = white = 0
            for sy in range(n):
                y = py + (sy + 0.5) / n
                for sx in range(n):
                    x = px + (sx + 0.5) / n
                    if inside_rounded(x, y, s, margin, radius):
                        shape += 1
                        if any(x0 <= x < x1 and y0 <= y < y1 for x0, y0, x1, y1 in rects):
                            white += 1
            total = n * n
            if shape == 0:
                row.append((0, 0, 0, 0))
                continue
            t = min(1.0, max(0.0, ((px + 0.5) + (py + 0.5)) / (2.0 * s)))
            base = [TOP_LEFT[i] + (BOTTOM_RIGHT[i] - TOP_LEFT[i]) * t for i in range(3)]
            w = white / shape
            color = [round(base[i] * (1 - w) + 255 * w) for i in range(3)]
            row.append((color[0], color[1], color[2], round(255 * shape / total)))
        rows.append(row)
    return rows


def png_bytes(rows):
    return png_bytes_rect(rows)


def png_bytes_rect(rows):
    """RGBA PNG of rows (top-down lists of (r, g, b, a)); any width and height."""
    height, width = len(rows), len(rows[0])
    raw = b"".join(b"\x00" + bytes(c for px in row for c in px) for row in rows)

    def chunk(kind, data):
        return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data) & 0xFFFFFFFF)

    return (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", width, height, 8, 6, 0, 0, 0)) +
            chunk(b"IDAT", zlib.compress(raw, 9)) + chunk(b"IEND", b""))


def dib_bytes(rows):
    s = len(rows)
    header = struct.pack("<IiiHHIIiiII", 40, s, s * 2, 1, 32, 0, 0, 0, 0, 0, 0)
    pixels = b"".join(bytes((b, g, r, a)) for row in reversed(rows) for (r, g, b, a) in row)
    mask_row = ((s + 31) // 32) * 4
    return header + pixels + b"\x00" * (mask_row * s)


def build_ico(frames):
    entries, images = [], []
    offset = 6 + 16 * len(frames)
    for size, data in frames:
        dim = 0 if size >= 256 else size
        entries.append(struct.pack("<BBBBHHII", dim, dim, 0, 0, 1, 32, len(data), offset))
        images.append(data)
        offset += len(data)
    return struct.pack("<HHH", 0, 1, len(frames)) + b"".join(entries) + b"".join(images)


def main():
    args = sys.argv[1:]
    preview = None
    if "--preview" in args:
        i = args.index("--preview")
        preview = args[i + 1]
        del args[i:i + 2]
    root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
    out = args[0] if args else os.path.join(root, "src", "CrispShot", "Assets", "app.ico")
    frames = []
    for size in SIZES:
        rows = render(size)
        frames.append((size, png_bytes(rows) if size >= 256 else dib_bytes(rows)))
        if preview and size == 256:
            with open(preview, "wb") as f:
                f.write(png_bytes(rows))
    with open(out, "wb") as f:
        f.write(build_ico(frames))
    print("wrote", out, "with sizes", ", ".join(str(s) for s in SIZES))


if __name__ == "__main__":
    main()
