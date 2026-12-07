#!/usr/bin/env python3
"""Compose the SorterReverser icon from the in-game panel screenshot, with a decorated background."""
from __future__ import annotations

import math
import random
from pathlib import Path

from PIL import Image, ImageDraw, ImageEnhance, ImageFilter

BASE = Path(__file__).resolve().parent.parent
SRC = BASE / "assets" / "panel-source.png"
OUT = BASE / "icon.png"

S = 1024
random.seed(20261205)

PANEL_BOX = (26, 14, 408, 304)   # panel inside the 434x328 screenshot
CHAMFER = 78
RADIUS = 26


def gradient(size: int) -> Image.Image:
    image = Image.new("RGB", (size, size), (6, 12, 20))
    draw = ImageDraw.Draw(image)
    for y in range(size):
        t = y / (size - 1)
        r = int(7 + 6 * t)
        g = int(15 + 28 * t)
        b = int(24 + 30 * t)
        draw.line([(0, y), (size, y)], fill=(r, g, b))
    glow = Image.new("L", (size, size), 0)
    gd = ImageDraw.Draw(glow)
    gd.ellipse((size * 0.16, size * 0.12, size * 0.84, size * 0.88), fill=90)
    glow = glow.filter(ImageFilter.GaussianBlur(size * 0.09))
    tint = Image.new("RGB", (size, size), (24, 92, 122))
    return Image.composite(tint, image, glow)


def chamfer_mask(size: tuple[int, int], cut: int, radius: int) -> Image.Image:
    w, h = size
    mask = Image.new("L", (w, h), 0)
    d = ImageDraw.Draw(mask)
    d.polygon([(cut, 0), (w - cut, 0), (w, cut), (w, h - cut),
               (w - cut, h), (cut, h), (0, h - cut), (0, cut)], fill=255)
    inner = Image.new("L", (w, h), 0)
    ImageDraw.Draw(inner).rounded_rectangle((0, 0, w - 1, h - 1), radius=radius, fill=255)
    return Image.composite(inner, mask, inner) if False else mask


def decor(image: Image.Image) -> None:
    layer = Image.new("RGBA", image.size, (0, 0, 0, 0))
    d = ImageDraw.Draw(layer)

    # faint blueprint grid
    for x in range(0, S, 64):
        d.line([(x, 0), (x, S)], fill=(120, 200, 230, 10), width=2)
    for y in range(0, S, 64):
        d.line([(0, y), (S, y)], fill=(120, 200, 230, 10), width=2)

    # stars
    for _ in range(90):
        x, y = random.randrange(S), random.randrange(S)
        r = random.choice((1, 1, 1, 2, 2, 3))
        a = random.randrange(40, 130)
        d.ellipse((x - r, y - r, x + r, y + r), fill=(190, 230, 250, a))

    # large reverse arcs behind the panel
    box = (110, 70, 914, 874)
    d.arc(box, start=200, end=330, fill=(86, 214, 255, 95), width=20)
    d.arc(box, start=20, end=150, fill=(36, 150, 196, 100), width=20)

    def head(tip, direction, length, width, fill):
        x, y = tip
        dx, dy = direction
        nx, ny = -dy, dx
        bx, by = x - dx * length, y - dy * length
        d.polygon([tip, (bx + nx * width / 2, by + ny * width / 2),
                   (bx - nx * width / 2, by - ny * width / 2)], fill=fill)

    head((806, 196), (0.72, -0.69), 64, 66, (86, 214, 255, 130))
    head((218, 748), (-0.72, 0.69), 64, 66, (36, 150, 196, 140))

    # circuit traces at the edges
    traces = [
        [(60, 250), (60, 150), (130, 90), (240, 90)],
        [(964, 780), (964, 880), (894, 940), (790, 940)],
        [(70, 800), (70, 900), (150, 960), (260, 960)],
    ]
    for points in traces:
        d.line(points, fill=(70, 170, 205, 55), width=5, joint="curve")
        for point in (points[0], points[-1]):
            d.rectangle((point[0] - 7, point[1] - 7, point[0] + 7, point[1] + 7),
                        fill=(86, 214, 255, 70))

    # cargo dots riding the arcs
    for angle, color in ((302, (196, 232, 246, 210)), (122, (255, 186, 96, 210))):
        rad = math.radians(angle)
        cx = box[0] + (box[2] - box[0]) / 2 + math.cos(rad) * (box[2] - box[0]) / 2
        cy = box[1] + (box[3] - box[1]) / 2 + math.sin(rad) * (box[3] - box[1]) / 2
        d.rounded_rectangle((cx - 16, cy - 16, cx + 16, cy + 16), radius=6, fill=color)

    image.alpha_composite(layer)


def frame(image: Image.Image) -> None:
    d = ImageDraw.Draw(image)
    d.rounded_rectangle((26, 26, S - 26, S - 26), radius=74, outline=(86, 214, 255, 120), width=7)
    d.rounded_rectangle((46, 46, S - 46, S - 46), radius=60, outline=(86, 214, 255, 45), width=3)
    # corner brackets
    L = 92
    for x, y, sx, sy in ((58, 58, 1, 1), (S - 58, 58, -1, 1),
                         (58, S - 58, 1, -1), (S - 58, S - 58, -1, -1)):
        d.line([(x, y), (x + sx * L, y)], fill=(120, 225, 255, 220), width=9)
        d.line([(x, y), (x, y + sy * L)], fill=(120, 225, 255, 220), width=9)


def main() -> None:
    image = gradient(S).convert("RGBA")
    decor(image)

    src = Image.open(SRC).convert("RGB").crop((26, 18, 408, 302))
    panel = Image.blend(src, Image.new("RGB", src.size, (18, 58, 88)), 0.26)
    r, g, b = panel.split()
    r = r.point(lambda v: int(v * 0.95))
    g = g.point(lambda v: int(v * 0.95))
    b = b.point(lambda v: min(255, int(v * 1.08 + 6)))
    panel = ImageEnhance.Contrast(Image.merge("RGB", (r, g, b))).enhance(1.08)
    width = 748
    height = round(panel.height * width / panel.width)
    panel = panel.resize((width, height), Image.LANCZOS).convert("RGBA")
    mask = Image.new("L", panel.size, 0)
    ImageDraw.Draw(mask).polygon([(92, 0), (width - 150, 0), (width, 150), (width, height - 92),
                                  (width - 92, height), (92, height), (0, height - 92), (0, 92)], fill=255)

    # soft glow and drop shadow
    glow = Image.new("RGBA", image.size, (0, 0, 0, 0))
    gd = ImageDraw.Draw(glow)
    gd.rounded_rectangle((132, 170, S - 132, S - 170), radius=60, fill=(60, 190, 230, 70))
    glow = glow.filter(ImageFilter.GaussianBlur(46))
    image.alpha_composite(glow)
    shadow = Image.new("RGBA", image.size, (0, 0, 0, 0))
    sd = ImageDraw.Draw(shadow)
    sd.rounded_rectangle((134, 196, S - 134, S - 168), radius=40, fill=(0, 0, 0, 160))
    shadow = shadow.filter(ImageFilter.GaussianBlur(26))
    image.alpha_composite(shadow)

    x = (S - width) // 2
    y = (S - height) // 2 - 10
    image.paste(panel, (x, y), mask)
    d = ImageDraw.Draw(image)
    d.polygon([(x + 92, y), (x + width - 150, y), (x + width, y + 150), (x + width, y + height - 92),
               (x + width - 92, y + height), (x + 92, y + height), (x, y + height - 92), (x, y + 92)],
              outline=(120, 225, 255, 220), width=5)

    frame(image)
    image.convert("RGB").resize((256, 256), Image.LANCZOS).save(OUT, optimize=True)
    print(OUT)


if __name__ == "__main__":
    main()
