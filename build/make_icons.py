# Copyright (c) 2026 Krzysztof Mazurkiewicz
# SPDX-License-Identifier: MIT
"""Draws the PDF Unplugged icon (a page with an unplugged plug) without any image library.
Writes src/PdfUnplugged/Assets/app.png (256), app.ico (16-256) and build/macos/app.icns."""
import math, os, struct, sys, zlib

RED = (217, 48, 37)
DARK = (60, 64, 67)
WHITE = (255, 255, 255)
GREY = (190, 194, 198)

def rrect(x, y, x0, y0, x1, y1, r):
    cx = min(max(x, x0 + r), x1 - r); cy = min(max(y, y0 + r), y1 - r)
    return (x - cx) ** 2 + (y - cy) ** 2 <= r * r and x0 <= x <= x1 and y0 <= y <= y1

def seg_dist(px, py, ax, ay, bx, by):
    dx, dy = bx - ax, by - ay
    t = max(0, min(1, ((px - ax) * dx + (py - ay) * dy) / (dx * dx + dy * dy)))
    return math.hypot(px - ax - t * dx, py - ay - t * dy)

def sample(x, y):
    """Colour at (x, y) in a 0..1 square, or None for transparent. Later shapes paint over earlier ones."""
    c = None
    # page with folded corner
    if rrect(x, y, 0.16, 0.06, 0.84, 0.94, 0.05) and not (x + (0.94 - y) * 0 > 0.64 and y < 0.06 + (x - 0.64)):
        c = GREY
        if rrect(x, y, 0.18, 0.08, 0.82, 0.92, 0.04) and not (y < 0.08 + (x - 0.62)):
            c = WHITE
    if 0.64 <= x <= 0.84 and 0.06 <= y <= 0.26 and y >= 0.06 + (x - 0.64) - 0.02 and x <= 0.84 and y - 0.06 >= x - 0.64 - 0.02:
        if y <= 0.26 and x >= 0.64 and (y - 0.06) >= (x - 0.64) - 0.015:
            c = GREY if (y - 0.06) - (x - 0.64) < 0.03 else (235, 237, 239)
    # text lines
    for ly in (0.20, 0.29, 0.38):
        if 0.27 <= x <= (0.55 if ly == 0.20 else 0.72) and abs(y - ly) < 0.018:
            c = (205, 208, 212)
    # cable (left), plug body, prongs
    if seg_dist(x, y, 0.05, 0.72, 0.30, 0.72) < 0.035: c = DARK
    if rrect(x, y, 0.28, 0.58, 0.50, 0.86, 0.05): c = RED
    for py in (0.65, 0.79):
        if 0.50 <= x <= 0.61 and abs(y - py) < 0.028: c = (150, 150, 150)
    # socket (right), with the gap that makes it "unplugged"
    if rrect(x, y, 0.70, 0.56, 0.95, 0.88, 0.06): c = DARK
    for py in (0.65, 0.79):
        if 0.70 <= x <= 0.80 and abs(y - py) < 0.03: c = (30, 30, 30)
    return c

def render(n, ss=4):
    rows = []
    for j in range(n):
        row = bytearray()
        for i in range(n):
            r = g = b = a = 0
            for sj in range(ss):
                for si in range(ss):
                    col = sample((i + (si + 0.5) / ss) / n, (j + (sj + 0.5) / ss) / n)
                    if col:
                        r += col[0]; g += col[1]; b += col[2]; a += 255
            k = ss * ss
            if a:
                row += bytes((r * 255 // a, g * 255 // a, b * 255 // a, a // k))
            else:
                row += b"\0\0\0\0"
        rows.append(bytes(row))
    return rows

def png(rows):
    n = len(rows)
    raw = b"".join(b"\0" + r for r in rows)
    def chunk(t, d): return struct.pack(">I", len(d)) + t + d + struct.pack(">I", zlib.crc32(t + d) & 0xFFFFFFFF)
    return b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", n, n, 8, 6, 0, 0, 0)) + chunk(b"IDAT", zlib.compress(raw, 9)) + chunk(b"IEND", b"")

def main(root):
    assets = os.path.join(root, "src", "PdfUnplugged", "Assets")
    mac = os.path.join(root, "build", "macos")
    os.makedirs(assets, exist_ok=True); os.makedirs(mac, exist_ok=True)
    pngs = {n: png(render(n)) for n in (16, 32, 48, 64, 128, 256, 512)}
    open(os.path.join(assets, "app.png"), "wb").write(pngs[256])
    sizes = (16, 32, 48, 256)
    ico = struct.pack("<HHH", 0, 1, len(sizes)); off = 6 + 16 * len(sizes); body = b""
    for n in sizes:
        d = pngs[n]
        ico += struct.pack("<BBBBHHII", n % 256, n % 256, 0, 0, 1, 32, len(d), off + len(body)); body += d
    open(os.path.join(assets, "app.ico"), "wb").write(ico + body)
    icns = b""
    for tag, n in ((b"ic07", 128), (b"ic08", 256), (b"ic09", 512)):
        icns += tag + struct.pack(">I", 8 + len(pngs[n])) + pngs[n]
    open(os.path.join(mac, "app.icns"), "wb").write(b"icns" + struct.pack(">I", 8 + len(icns)) + icns)
    print("icons written")

main(sys.argv[1] if len(sys.argv) > 1 else os.getcwd())
