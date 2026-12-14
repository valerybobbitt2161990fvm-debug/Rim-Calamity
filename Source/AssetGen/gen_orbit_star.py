#!/usr/bin/env python3
"""Build the orbit-star sprite shared by the dungeon arsenal and the Old Gods expansion."""
import math
import struct
import sys
import zlib
from pathlib import Path


def write_png(path, width, height, rgba):
    def chunk(tag, data):
        return (struct.pack('>I', len(data)) + tag + data
                + struct.pack('>I', zlib.crc32(tag + data) & 0xffffffff))

    raw = bytearray()
    for y in range(height):
        raw.append(0)
        raw += rgba[y * width * 4:(y + 1) * width * 4]

    ihdr = struct.pack('>IIBBBBB', width, height, 8, 6, 0, 0, 0)
    png = (b'\x89PNG\r\n\x1a\n' + chunk(b'IHDR', ihdr)
           + chunk(b'IDAT', zlib.compress(bytes(raw), 9)) + chunk(b'IEND', b''))
    with open(path, 'wb') as f:
        f.write(png)


def clamp01(x):
    return 0.0 if x < 0.0 else (1.0 if x > 1.0 else x)


def lerp(a, b, t):
    return a + (b - a) * t


def mix_color(c1, c2, t):
    t = clamp01(t)
    return tuple(lerp(c1[i], c2[i], t) for i in range(3))


def gen_orbit_star(path, size=96):
    """暗星：深色实心核压在暗金光环上，四根长芒 + 四根对角短芒
    先铺光环与芒（亮金越靠外越淡），再把近黑的核盖上去"""
    cx = cy = (size - 1) / 2.0
    px = bytearray()
    for y in range(size):
        for x in range(size):
            ux = (x - cx) / (size * 0.5)
            uy = (y - cy) / (size * 0.5)
            r = math.hypot(ux, uy)

            col = [0.0, 0.0, 0.0]
            a = 0.0

            def over(c, na):                     # alpha 混合一层
                nonlocal a
                if na <= 0.0:
                    return
                for i in range(3):
                    col[i] = col[i] * (1.0 - na) + c[i] * na
                a = a * (1.0 - na) + na

            # 光环
            over((0.46, 0.31, 0.07), clamp01(0.55 * math.exp(-((r / 0.30) ** 2))))
            over((0.72, 0.54, 0.17), clamp01(0.35 * math.exp(-((r / 0.16) ** 2))))
            # 长芒（水平/垂直）与短芒（对角），越靠尖端越淡
            for (ax, ay, length, width, amp) in (
                    (1.0, 0.0, 0.62, 0.040, 0.9), (0.0, 1.0, 0.62, 0.040, 0.9),
                    (0.707, 0.707, 0.34, 0.028, 0.7), (0.707, -0.707, 0.34, 0.028, 0.7)):
                along = ux * ax + uy * ay
                perp = abs(-ux * ay + uy * ax)
                if abs(along) < length:
                    fade = (1.0 - abs(along) / length) ** 1.6
                    spike = amp * fade * math.exp(-(perp / width) ** 2)
                    t = clamp01(abs(along) / length)
                    over(mix_color((0.98, 0.88, 0.58), (0.50, 0.35, 0.08), t), clamp01(spike))
            # 暗核压顶
            core = math.exp(-((r / 0.115) ** 6))
            over((0.035, 0.027, 0.012), clamp01(core))

            px += bytes((int(clamp01(col[0]) * 255), int(clamp01(col[1]) * 255),
                         int(clamp01(col[2]) * 255), int(clamp01(a) * 255)))
    write_png(path, size, size, px)


if __name__ == "__main__":
    mod_root = Path(sys.argv[1]) if len(sys.argv) > 1 else Path(__file__).resolve().parents[2]
    output = mod_root / "1.7/Textures/Things/Fleck/OldGodOrbitStar.png"
    output.parent.mkdir(parents=True, exist_ok=True)
    gen_orbit_star(output)
