#!/usr/bin/env python3
"""Generates src/CrispShot/Assets/app.ico: a rounded square with a blue-to-violet gradient and
white viewfinder corner marks. Standard library only, deterministic output.

Frames 16-64 px are classic 32-bit DIBs (what tray icons and every Windows version read best);
the 256 px frame is PNG-compressed, as Windows expects. Geometry is snapped to whole pixels per
size so small frames stay crisp, then anti-aliased with 4x4 supersampling.

Usage: python3 tools/make-icon.py [output.ico] [--preview preview.png]
       python3 tools/make-icon.py --store <assets-dir>
       python3 tools/make-icon.py --listing [packaging/store-images]

--store writes the Microsoft Store (MSIX) image set that packaging/AppxManifest.template.xml names,
with the resource qualifiers makepri understands (scale-200, targetsize-N, altform-unplated). The
unqualified file of each image is its scale-100 size. Tiles show the icon centred on transparency
over the manifest's BackgroundColor.

--listing writes the Partner Center listing art (committed under packaging/store-images, see
docs/STORE-SUBMISSION.md): 300x300 and 1080x1080 tile icons, a 720x1080 poster and a 1920x1080 hero
image. They show the icon and the name "CrispShot", drawn with a small built-in stroke alphabet so
the output does not depend on the fonts of the machine.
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
    s = len(rows)
    raw = b"".join(b"\x00" + bytes(c for px in row for c in px) for row in rows)

    def chunk(kind, data):
        return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data) & 0xFFFFFFFF)

    return (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", s, s, 8, 6, 0, 0, 0)) +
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


# (name, canvas width, canvas height, icon size, qualifier) for --store. An empty qualifier writes
# the unqualified (scale-100) file.
STORE_ASSETS = []
for _q, _f in (("", 1), (".scale-200", 2)):
    STORE_ASSETS += [
        ("Square44x44Logo", 44 * _f, 44 * _f, 44 * _f, _q),
        ("Square150x150Logo", 150 * _f, 150 * _f, 90 * _f, _q),
        ("Wide310x150Logo", 310 * _f, 150 * _f, 90 * _f, _q),
        ("StoreLogo", 50 * _f, 50 * _f, 50 * _f, _q),
    ]
STORE_ASSETS += [
    ("SmallTile", 71, 71, 44, ""),
    ("LargeTile", 310, 310, 186, ""),
]
# The taskbar, Start list and Explorer pick these by pixel size; the unplated variants are drawn
# without the tile colour behind them (the icon brings its own rounded square).
for _t in (16, 24, 32, 48, 256):
    STORE_ASSETS.append(("Square44x44Logo", _t, _t, _t, ".targetsize-%d" % _t))
    STORE_ASSETS.append(("Square44x44Logo", _t, _t, _t, ".targetsize-%d_altform-unplated" % _t))


def place(rows, width, height):
    """The icon rows centred on a transparent width x height canvas."""
    size = len(rows)
    left, top = (width - size) // 2, (height - size) // 2
    empty = (0, 0, 0, 0)
    canvas = [[empty] * width for _ in range(height)]
    for y, row in enumerate(rows):
        canvas[top + y][left:left + size] = row
    return canvas


def png_rect(rows):
    """PNG bytes for rows of any width and height."""
    height, width = len(rows), len(rows[0])
    raw = b"".join(b"\x00" + bytes(c for px in row for c in px) for row in rows)

    def chunk(kind, data):
        return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data) & 0xFFFFFFFF)

    return (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", width, height, 8, 6, 0, 0, 0)) +
            chunk(b"IDAT", zlib.compress(raw, 9)) + chunk(b"IEND", b""))


def store_assets(out_dir):
    os.makedirs(out_dir, exist_ok=True)
    cache = {}
    for name, width, height, icon, qualifier in STORE_ASSETS:
        if icon not in cache:
            cache[icon] = render(icon)
        path = os.path.join(out_dir, name + qualifier + ".png")
        with open(path, "wb") as f:
            f.write(png_rect(place(cache[icon], width, height)))
    print("wrote", len(STORE_ASSETS), "Store images to", out_dir)


# ---------------------------------------------------------------- listing art (--listing)

TILE_BACK = ((0x1B, 0x1F, 0x3B), (0x2A, 0x24, 0x5C))  # the manifest BackgroundColor, towards violet
WORDMARK = "CrispShot"
STROKE = 0.2      # stroke width, in x-heights
CAP = 1.42        # cap height, in x-heights
GAP = 0.2         # space between letters (ink to ink), in x-heights

# Each glyph is a list of strokes on a baseline at y=0, y up, x-height 1. ("l", x0, y0, x1, y1) is a
# straight stroke (a dot when both ends meet); ("a", cx, cy, rx, ry, a0, a1) an elliptic arc from
# angle a0 to a1 in degrees (anticlockwise when a1 > a0).
GLYPHS = {
    "C": [("a", 0.62, 0.71, 0.62, 0.71, 48, 312)],
    "r": [("l", 0, 0, 0, 1), ("a", 0.48, 0.5, 0.48, 0.48, 180, 62)],
    "i": [("l", 0, 0, 0, 1), ("l", 0, 1.38, 0, 1.38)],
    "s": [("a", 0.31, 0.75, 0.28, 0.25, 24, 270), ("a", 0.31, 0.25, 0.31, 0.25, 90, -156)],
    "p": [("l", 0, 1, 0, -0.48), ("a", 0.5, 0.5, 0.5, 0.5, 0, 360)],
    "S": [("a", 0.47, 1.065, 0.45, 0.355, 24, 270), ("a", 0.47, 0.355, 0.5, 0.355, 90, -156)],
    "h": [("l", 0, 0, 0, 1.48), ("a", 0.44, 0.56, 0.44, 0.44, 180, 0), ("l", 0.88, 0.56, 0.88, 0)],
    "o": [("a", 0.52, 0.5, 0.52, 0.5, 0, 360)],
    "t": [("l", 0.22, 1.3, 0.22, 0.3), ("a", 0.52, 0.3, 0.3, 0.3, 180, 292), ("l", 0, 1, 0.6, 1)],
}


def glyph_segments(strokes, step):
    """Straight segments (x-height units) approximating a glyph; arcs in pieces of about `step`."""
    import math
    segments = []
    for s in strokes:
        if s[0] == "l":
            segments.append(s[1:])
            continue
        _, cx, cy, rx, ry, a0, a1 = s
        n = max(8, int(abs(a1 - a0) / 360 * 2 * math.pi * max(rx, ry) / step) + 1)
        pts = [(cx + rx * math.cos(math.radians(a0 + (a1 - a0) * k / n)),
                cy + ry * math.sin(math.radians(a0 + (a1 - a0) * k / n))) for k in range(n + 1)]
        segments += [(pts[k][0], pts[k][1], pts[k + 1][0], pts[k + 1][1]) for k in range(n)]
    return segments


def wordmark(cap_px):
    """(coverage rows, width, height, baseline) for WORDMARK with a cap height of cap_px pixels."""
    unit = cap_px / CAP
    half = STROKE * unit / 2
    segments, x = [], 0.0
    for ch in WORDMARK:
        strokes = GLYPHS[ch]
        segs = glyph_segments(strokes, 3.0 / unit)
        xs = [v for sg in segs for v in (sg[0], sg[2])]
        left, right = min(xs), max(xs)
        segments += [((a - left + x) * unit, (b) * unit, (c - left + x) * unit, (d) * unit) for a, b, c, d in segs]
        x += right - left + STROKE + GAP
    width = int((x - GAP) * unit + 2 * half + 4)
    top, bottom = 1.48 * unit + half + 2, 0.48 * unit + half + 2
    height = int(top + bottom)
    baseline = top
    cover = [[0.0] * width for _ in range(height)]
    for x0, y0, x1, y1 in segments:
        # Pixel space: x shifted by the stroke half width, y flipped around the baseline.
        ax, ay, bx, by = x0 + half + 2, baseline - y0, x1 + half + 2, baseline - y1
        dx, dy = bx - ax, by - ay
        length2 = dx * dx + dy * dy
        lo_x, hi_x = int(min(ax, bx) - half - 2), int(max(ax, bx) + half + 3)
        lo_y, hi_y = int(min(ay, by) - half - 2), int(max(ay, by) + half + 3)
        for py in range(max(0, lo_y), min(height, hi_y)):
            row = cover[py]
            cy = py + 0.5
            for px in range(max(0, lo_x), min(width, hi_x)):
                cx = px + 0.5
                t = 0.0 if length2 == 0 else max(0.0, min(1.0, ((cx - ax) * dx + (cy - ay) * dy) / length2))
                ex, ey = cx - (ax + t * dx), cy - (ay + t * dy)
                c = half + 0.5 - (ex * ex + ey * ey) ** 0.5
                if c > row[px]:
                    row[px] = 1.0 if c >= 1 else c
    return cover, width, height, baseline


def icon_rows_fast(s):
    """render(s) for large sizes: 4x4 supersampling only where a pixel's corners disagree (every
    feature is wider than a pixel at these sizes, so a pixel whose corners agree is uniform)."""
    margin, radius, inset, stroke, arm = geometry(s)
    rects = marks(s, inset, stroke, arm)

    def sample(x, y):
        if not inside_rounded(x, y, s, margin, radius):
            return 0
        return 2 if any(x0 <= x < x1 and y0 <= y < y1 for x0, y0, x1, y1 in rects) else 1

    corners = [[sample(x, y) for x in range(s + 1)] for y in range(s + 1)]
    n = SAMPLES
    rows = []
    for py in range(s):
        row = []
        for px in range(s):
            k = corners[py][px]
            if k == corners[py][px + 1] == corners[py + 1][px] == corners[py + 1][px + 1]:
                shape, white, total = (0, 0, 1) if k == 0 else (1, 1 if k == 2 else 0, 1)
            else:
                shape = white = 0
                total = n * n
                for sy in range(n):
                    for sx in range(n):
                        v = sample(px + (sx + 0.5) / n, py + (sy + 0.5) / n)
                        shape += v > 0
                        white += v == 2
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


class Canvas:
    """An opaque RGB image with a diagonal gradient, onto which the icon and text are blended."""

    def __init__(self, width, height, glow=None):
        self.width, self.height = width, height
        (r0, g0, b0), (r1, g1, b1) = TILE_BACK
        self.rows = []
        span = float(width + height)
        for y in range(height):
            row = bytearray(width * 3)
            for x in range(width):
                t = (x + y) / span
                r, g, b = r0 + (r1 - r0) * t, g0 + (g1 - g0) * t, b0 + (b1 - b0) * t
                if glow:
                    gx, gy, gr = glow
                    d2 = ((x - gx) ** 2 + (y - gy) ** 2) / (gr * gr)
                    if d2 < 1:
                        k = 0.22 * (1 - d2) ** 2
                        r, g, b = r + (0x25 - r) * k + 40 * k, g + (0x7B - g) * k, b + (0xFF - b) * k
                row[x * 3:x * 3 + 3] = bytes((min(255, round(r)), min(255, round(g)), min(255, round(b))))
            self.rows.append(row)

    def blend(self, x, y, r, g, b, a):
        if a <= 0 or not (0 <= x < self.width and 0 <= y < self.height):
            return
        row, i = self.rows[y], x * 3
        row[i] = round(row[i] + (r - row[i]) * a)
        row[i + 1] = round(row[i + 1] + (g - row[i + 1]) * a)
        row[i + 2] = round(row[i + 2] + (b - row[i + 2]) * a)

    def icon(self, size, left, top):
        for y, row in enumerate(icon_rows_fast(size)):
            for x, (r, g, b, a) in enumerate(row):
                self.blend(left + x, top + y, r, g, b, a / 255.0)

    def text(self, cap_px, left, baseline_y, colour=(255, 255, 255)):
        cover, width, height, baseline = wordmark(cap_px)
        top = int(round(baseline_y - baseline))
        for y in range(height):
            row = cover[y]
            for x in range(width):
                if row[x] > 0:
                    self.blend(left + x, top + y, colour[0], colour[1], colour[2], row[x])
        return width

    def png(self):
        raw = b"".join(b"\x00" + bytes(row) for row in self.rows)

        def chunk(kind, data):
            return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data) & 0xFFFFFFFF)

        return (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", self.width, self.height, 8, 2, 0, 0, 0)) +
                chunk(b"IDAT", zlib.compress(raw, 9)) + chunk(b"IEND", b""))


def listing_images(out_dir):
    os.makedirs(out_dir, exist_ok=True)

    def save(name, canvas):
        with open(os.path.join(out_dir, name), "wb") as f:
            f.write(canvas.png())
        print("wrote", os.path.join(out_dir, name), "%dx%d" % (canvas.width, canvas.height))

    # Tile icons: the icon on the tile colour, no transparency.
    for size in (300, 1080):
        icon = round(size * 0.72)
        c = Canvas(size, size)
        c.icon(icon, (size - icon) // 2, (size - icon) // 2)
        save("tile-icon-%d.png" % size, c)

    # Poster (2:3): icon above the name.
    c = Canvas(720, 1080, glow=(360, 430, 420))
    icon = 300
    c.icon(icon, (720 - icon) // 2, 280)
    cap = 92
    _, width, _, _ = wordmark(cap)
    c.text(cap, (720 - width) // 2, 280 + icon + 70 + cap)
    save("poster-720x1080.png", c)

    # Hero (16:9): icon and name side by side, centred.
    c = Canvas(1920, 1080, glow=(960, 540, 760))
    icon, cap, gap = 280, 150, 64
    _, width, _, _ = wordmark(cap)
    left = (1920 - (icon + gap + width)) // 2
    c.icon(icon, left, (1080 - icon) // 2)
    c.text(cap, left + icon + gap, 540 + cap // 2)
    save("hero-1920x1080.png", c)


def main():
    args = sys.argv[1:]
    if "--store" in args:
        store_assets(args[args.index("--store") + 1])
        return
    if "--listing" in args:
        i = args.index("--listing")
        root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
        listing_images(args[i + 1] if len(args) > i + 1 else os.path.join(root, "packaging", "store-images"))
        return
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
