#!/usr/bin/env python3
"""Draws the Pol app icon (cobalt rounded square + white suspension bridge) and writes
the Windows .ico plus Android mipmap PNGs. Pure Python, no third-party packages.

Usage: python3 native/tools/make_icons.py   (from the project root)
"""
import math
import os
import struct
import zlib

BG_TOP = (59, 130, 246)     # #3B82F6
BG_BOTTOM = (29, 78, 216)   # #1D4ED8
FG = (255, 255, 255)


def clamp(v, lo=0.0, hi=1.0):
    return lo if v < lo else hi if v > hi else v


def sd_segment(px, py, ax, ay, bx, by):
    vx, vy = bx - ax, by - ay
    wx, wy = px - ax, py - ay
    t = clamp((wx * vx + wy * vy) / (vx * vx + vy * vy))
    return math.hypot(px - (ax + vx * t), py - (ay + vy * t))


def sd_round_rect(px, py, half, r):
    qx = abs(px - 0.5) - half + r
    qy = abs(py - 0.5) - half + r
    return math.hypot(max(qx, 0.0), max(qy, 0.0)) + min(max(qx, qy), 0.0) - r


def line_cov(px, py, ax, ay, bx, by, width, pixel):
    d = sd_segment(px, py, ax, ay, bx, by) - width * 0.5
    return clamp(0.5 - d / pixel)


# Bridge geometry in 0..1 icon space (same proportions as Theme.DrawBridge / BridgeView).
DECK_Y = 0.705
TOP_Y = 0.255
T1_X, T2_X = 0.32, 0.68
LEFTS = [(0.16, DECK_Y), (0.84, DECK_Y)]

CABLE_P0 = (T1_X, TOP_Y)
CABLE_P1 = (0.5, 0.585)
CABLE_P2 = (T2_X, TOP_Y)


def cable_points(steps=14):
    pts = []
    for i in range(steps + 1):
        t = i / steps
        x = (1 - t) ** 2 * CABLE_P0[0] + 2 * t * (1 - t) * CABLE_P1[0] + t * t * CABLE_P2[0]
        y = (1 - t) ** 2 * CABLE_P0[1] + 2 * t * (1 - t) * CABLE_P1[1] + t * t * CABLE_P2[1]
        pts.append((x, y))
    return pts


CABLE = cable_points()


def cable_y_at(t):
    return (1 - t) ** 2 * CABLE_P0[1] + 2 * t * (1 - t) * CABLE_P1[1] + t * t * CABLE_P2[1]


def sample(x, y, pixel):
    """Returns (r, g, b, a) floats 0..1 for a point in icon space."""
    bg = sd_round_rect(x, y, 0.5, 0.225)
    bg_a = clamp(0.5 - bg / pixel)
    if bg_a <= 0.0:
        return (0.0, 0.0, 0.0, 0.0)

    # vertical gradient background
    mix = clamp(y)
    r = (BG_TOP[0] + (BG_BOTTOM[0] - BG_TOP[0]) * mix) / 255.0
    g = (BG_TOP[1] + (BG_BOTTOM[1] - BG_TOP[1]) * mix) / 255.0
    b = (BG_TOP[2] + (BG_BOTTOM[2] - BG_TOP[2]) * mix) / 255.0

    # subtle highlight arc behind the bridge (gives the flat icon some depth)
    hl = clamp(0.5 - (math.hypot(x - 0.5, y - 1.08) - 0.62) / pixel)
    hl *= 0.10
    r += (1.0 - r) * hl
    g += (1.0 - g) * hl
    b += (1.0 - b) * hl

    white = 0.0

    def stroke(ax, ay, bx, by, width, alpha=1.0):
        nonlocal white
        c = line_cov(x, y, ax, ay, bx, by, width, pixel) * alpha
        if c > white:
            white = c

    # deck
    stroke(0.16, DECK_Y, 0.84, DECK_Y, 0.042)
    # outer cables
    stroke(LEFTS[0][0], LEFTS[0][1], T1_X, TOP_Y, 0.038)
    stroke(T2_X, TOP_Y, LEFTS[1][0], LEFTS[1][1], 0.038)
    # towers
    stroke(T1_X, TOP_Y, T1_X, DECK_Y, 0.060)
    stroke(T2_X, TOP_Y, T2_X, DECK_Y, 0.060)
    # main cable
    for i in range(len(CABLE) - 1):
        stroke(CABLE[i][0], CABLE[i][1], CABLE[i + 1][0], CABLE[i + 1][1], 0.036)
    # hangers
    for t in (1 / 3, 0.5, 2 / 3):
        hx = T1_X + (T2_X - T1_X) * t
        stroke(hx, cable_y_at(t) + 0.012, hx, DECK_Y - 0.01, 0.022, 0.85)

    r = r + (FG[0] / 255.0 - r) * white
    g = g + (FG[1] / 255.0 - g) * white
    b = b + (FG[2] / 255.0 - b) * white
    return (r, g, b, bg_a)


def render_master(size=256):
    ss = 2  # 2x supersample inside each output pixel
    pix = 1.0 / (size * ss)
    rows = []
    for py in range(size):
        row = bytearray(size * 4)
        for px in range(size):
            ar = ag = ab = aa = 0.0
            for sy in range(ss):
                for sx in range(ss):
                    x = (px + (sx + 0.5) / ss) / size
                    y = (py + (sy + 0.5) / ss) / size
                    r, g, b, a = sample(x, y, pix)
                    ar += r * a
                    ag += g * a
                    ab += b * a
                    aa += a
            n = ss * ss
            sum_a = aa
            if sum_a > 0.0001:
                ar = ar / sum_a
                ag = ag / sum_a
                ab = ab / sum_a
            o = px * 4
            row[o] = int(clamp(ar) * 255 + 0.5)
            row[o + 1] = int(clamp(ag) * 255 + 0.5)
            row[o + 2] = int(clamp(ab) * 255 + 0.5)
            row[o + 3] = int(clamp(sum_a / n) * 255 + 0.5)
        rows.append(bytes(row))
    return size, rows


def resize(master, msize, rows, size):
    out = []
    for y in range(size):
        y0 = y * msize / size
        y1 = (y + 1) * msize / size
        row = bytearray(size * 4)
        for x in range(size):
            x0 = x * msize / size
            x1 = (x + 1) * msize / size
            ar = ag = ab = aa = wsum = 0.0
            iy = int(y0)
            while iy < y1 and iy < msize:
                wy = min(y1, iy + 1) - max(y0, iy)
                ix = int(x0)
                src = rows[iy]
                while ix < x1 and ix < msize:
                    wx = min(x1, ix + 1) - max(x0, ix)
                    w = wx * wy
                    o = ix * 4
                    a = src[o + 3] / 255.0
                    ar += src[o] * a * w
                    ag += src[o + 1] * a * w
                    ab += src[o + 2] * a * w
                    aa += a * w
                    wsum += w
                    ix += 1
                iy += 1
            o = x * 4
            if wsum > 0 and aa > 0:
                row[o] = int(clamp(ar / aa, 0.0, 255.0) + 0.5)
                row[o + 1] = int(clamp(ag / aa, 0.0, 255.0) + 0.5)
                row[o + 2] = int(clamp(ab / aa, 0.0, 255.0) + 0.5)
                row[o + 3] = int(clamp(aa / wsum) * 255 + 0.5)
        out.append(bytes(row))
    return out


def png_bytes(size, rows):
    raw = b''.join(b'\x00' + bytes(r) for r in rows)

    def chunk(tag, data):
        return struct.pack('>I', len(data)) + tag + data + struct.pack('>I', zlib.crc32(tag + data) & 0xffffffff)

    return (b'\x89PNG\r\n\x1a\n'
            + chunk(b'IHDR', struct.pack('>IIBBBBB', size, size, 8, 6, 0, 0, 0))
            + chunk(b'IDAT', zlib.compress(raw, 9))
            + chunk(b'IEND', b''))


def ico_bytes(entries):
    count = len(entries)
    out = struct.pack('<HHH', 0, 1, count)
    offset = 6 + 16 * count
    table = b''
    data = b''
    for size, png in entries:
        dim = 0 if size >= 256 else size
        table += struct.pack('<BBBBHHII', dim, dim, 0, 0, 1, 32, len(png), offset)
        offset += len(png)
        data += png
    return out + table + data


def main():
    msize, rows = render_master()
    sizes = [16, 24, 32, 48, 64, 72, 96, 128, 144, 192, 256]
    pngs = {}
    for s in sizes:
        pngs[s] = png_bytes(s, resize(msize, msize, rows, s))

    root = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
    ico_path = os.path.join(root, 'native', 'windows', 'icon.ico')
    with open(ico_path, 'wb') as f:
        f.write(ico_bytes([(s, pngs[s]) for s in [16, 24, 32, 48, 64, 128, 256]]))
    print('wrote', ico_path, os.path.getsize(ico_path), 'bytes')

    android = {
        'mdpi': 48, 'hdpi': 72, 'xhdpi': 96, 'xxhdpi': 144, 'xxxhdpi': 192,
    }
    for bucket, s in android.items():
        d = os.path.join(root, 'native', 'android', 'app', 'src', 'main', 'res', 'mipmap-' + bucket)
        os.makedirs(d, exist_ok=True)
        p = os.path.join(d, 'ic_launcher.png')
        with open(p, 'wb') as f:
            f.write(pngs[s])
        print('wrote', p, len(pngs[s]), 'bytes')


if __name__ == '__main__':
    main()
