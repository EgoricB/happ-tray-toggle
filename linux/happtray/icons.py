"""Network-order ARGB tray pixmaps matching the Windows art in src/Icons.cs."""

from bisect import bisect_left, bisect_right
from functools import lru_cache

FRAME_MS = 40
FRAME_COUNT = 12
_SIZES = (16, 22, 32, 48)
_GREEN = bytes((30, 213, 91))
_PALETTE = tuple(bytes((a,)) + _GREEN for a in range(256))


@lru_cache(maxsize=None)
def _samples(x, y):
    # Distances in one quadrant are shared across icon sizes and frames.
    # Sorting lets us count covered subpixels without redoing the 8x8 grid.
    return sorted((x + (sx + .5) / 8) ** 2 + (y + (sy + .5) / 8) ** 2
                  for sx in range(8) for sy in range(8))


@lru_cache(maxsize=len(_SIZES) * 2 * (FRAME_COUNT + 1))
def _draw(size, connected, frame):
    radius = size * .413
    inner = outer = opacity = 0
    if frame:
        index = frame - 1
        t = index / FRAME_COUNT
        release = max(0, (index - 2) / (FRAME_COUNT - 2))
        radius *= .82 if index == 0 else .69 + .31 * release ** 2 * (3 - 2 * release)
        outer = size * (.33 + .17 * (1 - (1 - t) ** 3))
        inner = outer - max(1, size * .052)
        opacity = round(220 * (1 - t))
    hole = 0 if connected else radius * (.272 / .413)

    rows = []
    for y in range(size // 2):
        half = []
        for x in range(size // 2):
            samples = _samples(x, y)
            edge = bisect_right(samples, radius * radius)
            alpha = 255 * (edge - bisect_left(samples, hole * hole))
            if opacity:
                # The ripple must not add its opacity on top of the button.
                start = max(edge, bisect_left(samples, inner * inner))
                alpha += opacity * max(0, bisect_right(samples, outer * outer) - start)
            half.append(_PALETTE[(alpha + 32) // 64] if alpha else bytes(4))
        rows.append(b"".join(half[::-1] + half))
    return b"".join(rows[::-1] + rows)


def pixmaps(connected: bool, frame: int = 0) -> list:
    """Return StatusNotifierItem IconPixmap entries. 0 is idle, 1..12 pulse."""
    if not 0 <= frame <= FRAME_COUNT:
        raise ValueError("invalid animation frame")
    return [(size, size, _draw(size, connected, frame)) for size in _SIZES]
