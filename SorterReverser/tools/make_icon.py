#!/usr/bin/env python3
"""Generate SorterReverser's Thunderstore icon (256x256, drawn at 4x)."""
from pathlib import Path

from PIL import Image, ImageDraw

SIZE = 1024  # supersampled canvas, downscaled to 256
OUT = Path(__file__).resolve().parent.parent / "icon.png"

BG_TOP = (13, 34, 51)
BG_BOTTOM = (18, 58, 78)
STEEL = (206, 232, 244)
STEEL_DARK = (150, 186, 202)
ORANGE = (244, 162, 60)
ORANGE_DARK = (196, 118, 28)
CYAN = (86, 214, 255)
CYAN_DARK = (36, 150, 196)


def rounded(draw, box, radius, fill, outline=None, width=0):
    draw.rounded_rectangle(box, radius=radius, fill=fill, outline=outline, width=width)


def arrow_head(draw, tip, direction, length, width, fill):
    x, y = tip
    dx, dy = direction
    nx, ny = -dy, dx
    base = (x - dx * length, y - dy * length)
    draw.polygon([
        tip,
        (base[0] + nx * width / 2, base[1] + ny * width / 2),
        (base[0] - nx * width / 2, base[1] - ny * width / 2),
    ], fill=fill)


def main() -> None:
    image = Image.new("RGB", (SIZE, SIZE), BG_TOP)
    draw = ImageDraw.Draw(image)
    # vertical gradient
    for y in range(SIZE):
        t = y / (SIZE - 1)
        color = tuple(int(BG_TOP[i] * (1 - t) + BG_BOTTOM[i] * t) for i in range(3))
        draw.line([(0, y), (SIZE, y)], fill=color)

    # subtle grid lines
    grid = Image.new("RGBA", (SIZE, SIZE), (0, 0, 0, 0))
    gd = ImageDraw.Draw(grid)
    for x in range(0, SIZE, 64):
        gd.line([(x, 0), (x, SIZE)], fill=(255, 255, 255, 12), width=2)
    for y in range(0, SIZE, 64):
        gd.line([(0, y), (SIZE, y)], fill=(255, 255, 255, 12), width=2)
    image = Image.alpha_composite(image.convert("RGBA"), grid)

    draw = ImageDraw.Draw(image)
    # left and right storage blocks
    for cx in (250, 774):
        rounded(draw, (cx - 118, 452, cx + 118, 692), 34, STEEL, CYAN_DARK, 6)
        rounded(draw, (cx - 86, 486, cx + 86, 658), 22, STEEL_DARK)
        for row in range(2):
            for col in range(2):
                x = cx - 44 + col * 58
                y = 520 + row * 62
                rounded(draw, (x - 18, y - 18, x + 18, y + 18), 8,
                        (36, 92, 120) if (row + col) % 2 == 0 else (60, 130, 160))

    # sorter arm between the blocks
    draw.line([(368, 622), (560, 470)], fill=ORANGE_DARK, width=46)
    draw.line([(368, 622), (560, 470)], fill=ORANGE, width=34)
    arrow_head(draw, (600, 438), (0.86, -0.51), 96, 96, ORANGE)
    rounded(draw, (330, 640, 430, 700), 22, ORANGE_DARK)
    rounded(draw, (330, 636, 430, 696), 22, ORANGE)

    # circular reverse arrows
    ring = Image.new("RGBA", (SIZE, SIZE), (0, 0, 0, 0))
    rd = ImageDraw.Draw(ring)
    box = (272, 152, 752, 632)
    rd.arc(box, start=205, end=330, fill=CYAN + (255,), width=34)
    rd.arc(box, start=25, end=150, fill=CYAN_DARK + (255,), width=34)
    arrow_head(rd, (700, 254), (0.62, -0.78), 84, 78, CYAN)
    arrow_head(rd, (324, 530), (-0.62, 0.78), 84, 78, CYAN_DARK)
    image = Image.alpha_composite(image, ring)

    # thin outer frame
    draw = ImageDraw.Draw(image)
    rounded(draw, (16, 16, SIZE - 16, SIZE - 16), 96, None, CYAN + (170,), 8)

    image.convert("RGB").resize((256, 256), Image.LANCZOS).save(OUT, optimize=True)
    print(OUT)


if __name__ == "__main__":
    main()
