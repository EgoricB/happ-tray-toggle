"""Build a multi-resolution Happ Tray Toggle application icon with stdlib only."""

import math
import struct
import sys
import zlib
from pathlib import Path


def byte(value):
    return max(0, min(255, round(value)))


def tile(x, y):
    # Continuous corners, with a 100 px inset on the 1024 px canvas.
    dx, dy = max(0, abs(x) - .16), max(0, abs(y) - .16)
    return .24234375 - (dx ** 2.5 + dy ** 2.5) ** .4


def pixel(x, y):
    edge = tile(x, y)
    shadow = 74 * math.exp(min(0, tile(x, y - .014) / .012))
    if edge < -.0005:
        return 0, 0, 0, byte(shadow)

    # Dark graphite, a shallow bevel and a soft reflection of the green ring.
    d = math.hypot(x, y)
    light = .5 - .48 * x - .96 * y
    bezel = (14 + 90 * light) * math.exp(-abs(edge - .002) / .0024)
    base = 13 + 36 * light ** 2 + bezel
    glow = math.exp(-((d - .23) / .094) ** 2)
    shade = math.exp(-((math.hypot(x, y - .013) - .23) / .056) ** 2)
    base *= 1 - .77 * shade
    r, g, b = base, base + 3 + 25 * glow, base + 7 + 7 * glow

    # The upper-left rim catches a narrow specular highlight. The lower edge
    # refracts into emerald so the ring stays legible at small Dock sizes.
    rim = .0475 - abs(d - .23)
    if rim > -.0005:
        t = .5 - (.44 * x + .9 * y) / .56
        lit = t if d > .23 else 1 - t
        bevel = math.exp(-abs(rim - .003) / .004)
        shine = 95 * lit ** 2 * bevel + 26 * math.exp(-((d - .247) / .018) ** 2) * t
        depth = 1 - .22 * (1 - lit) * bevel
        mix = min(1, max(0, .5 + rim * 1024))
        red = 3 + 137 * t ** 2
        green = 189 + 75 * t
        blue = 103 - 23 * t
        r = (1 - mix) * r + mix * (red * depth + shine)
        g = (1 - mix) * g + mix * (green * depth + shine)
        b = (1 - mix) * b + mix * (blue * depth + shine)

    cover = min(1, max(0, .5 + edge * 1024))
    alpha = 255 * cover + (1 - cover) * shadow
    weight = 255 * cover / alpha
    return byte(r * weight), byte(g * weight), byte(b * weight), byte(alpha)


def halve(rows):
    # Average premultiplied colors to avoid dark fringes on transparent edges.
    result = []
    for top, bottom in zip(rows[::2], rows[1::2]):
        row = bytearray()
        for i in range(0, len(top), 8):
            alpha = top[i + 3] + top[i + 7] + bottom[i + 3] + bottom[i + 7]
            for c in range(i, i + 3):
                total = (top[c] * top[i + 3] + top[c + 4] * top[i + 7] +
                         bottom[c] * bottom[i + 3] + bottom[c + 4] * bottom[i + 7])
                row.append((total + alpha // 2) // alpha if alpha else 0)
            row.append((alpha + 2) // 4)
        result.append(row)
    return result


def png(rows):
    def chunk(tag, data):
        return struct.pack('>I', len(data)) + tag + data + struct.pack('>I', zlib.crc32(tag + data))

    header = struct.pack('>IIBBBBB', len(rows), len(rows), 8, 6, 0, 0, 0)
    pixels = b''.join(b'\x00' + row for row in rows)
    return (b'\x89PNG\r\n\x1a\n' + chunk(b'IHDR', header) + chunk(b'sRGB', b'\x00') +
            chunk(b'IDAT', zlib.compress(pixels, 9)) + chunk(b'IEND', b''))


def icon():
    axis = [(i + .5) / 1024 - .5 for i in range(1024)]
    rows = [bytes(c for x in axis for c in pixel(x, y)) for y in axis]
    images = {}
    while True:
        images[len(rows)] = png(rows)
        if len(rows) == 16:
            break
        rows = halve(rows)

    # ICNS includes both normal and Retina slots even when pixel sizes match.
    entries = [(b'icp4', 16), (b'icp5', 32), (b'icp6', 64), (b'ic07', 128),
               (b'ic08', 256), (b'ic09', 512), (b'ic10', 1024), (b'ic11', 32),
               (b'ic12', 64), (b'ic13', 256), (b'ic14', 512)]
    payload = b''.join(tag + struct.pack('>I', 8 + len(images[size])) + images[size]
                       for tag, size in entries)
    return b'icns' + struct.pack('>I', 8 + len(payload)) + payload


if __name__ == '__main__':
    if len(sys.argv) != 2:
        sys.exit('Usage: python3 make_icon.py <output.icns>')
    Path(sys.argv[1]).write_bytes(icon())
