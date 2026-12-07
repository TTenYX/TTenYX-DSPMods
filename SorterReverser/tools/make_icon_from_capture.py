#!/usr/bin/env python3
"""Build a Thunderstore icon from an in-game sorter panel capture.

Usage:
    python tools/make_icon_from_capture.py --shot panel.png --rect panel.json [--variant panel|arrows]
"""
from __future__ import annotations

import argparse
import json
from pathlib import Path

from PIL import Image, ImageDraw

BASE = Path(__file__).resolve().parent.parent
BG_TOP = (13, 34, 51)
BG_BOTTOM = (18, 58, 78)
CYAN = (86, 214, 255)
CYAN_DARK = (36, 150, 196)


def crop_panel(shot: Path, meta: dict) -> Image.Image:
    image = Image.open(shot).convert("RGB")
    width, height = image.size
    scale_x = width / meta["screen"][0]
    scale_y = height / meta["screen"][1]
    x = meta["x"] * scale_x
    y = meta["y"] * scale_y
    w = meta["width"] * scale_x
    h = meta["height"] * scale_y
    left = max(0, round(x) - 2)
    top = max(0, round(height - y - h) - 2)
    right = min(width, round(x + w) + 2)
    bottom = min(height, round(height - y) + 2)
    return image.crop((left, top, right, bottom))


def background(size: int = 256) -> Image.Image:
    image = Image.new("RGB", (size, size), BG_TOP)
    draw = ImageDraw.Draw(image)
    for y in range(size):
        t = y / (size - 1)
        draw.line([(0, y), (size, y)], fill=tuple(int(BG_TOP[i] * (1 - t) + BG_BOTTOM[i] * t) for i in range(3)))
    return image


def rounded_mask(size: tuple[int, int], radius: int) -> Image.Image:
    mask = Image.new("L", size, 0)
    ImageDraw.Draw(mask).rounded_rectangle((0, 0, size[0] - 1, size[1] - 1), radius=radius, fill=255)
    return mask


def arrow_head(draw, tip, direction, length, width, fill):
    x, y = tip
    dx, dy = direction
    nx, ny = -dy, dx
    base = (x - dx * length, y - dy * length)
    draw.polygon([tip,
                  (base[0] + nx * width / 2, base[1] + ny * width / 2),
                  (base[0] - nx * width / 2, base[1] - ny * width / 2)], fill=fill)


def draw_arrows(image: Image.Image) -> None:
    layer = Image.new("RGBA", image.size, (0, 0, 0, 0))
    draw = ImageDraw.Draw(layer)
    box = (150, 150, 262, 262)
    draw.ellipse((140, 140, 272, 272), fill=(8, 20, 30, 210))
    draw.arc(box, start=200, end=330, fill=CYAN + (255,), width=10)
    draw.arc(box, start=20, end=150, fill=CYAN_DARK + (255,), width=10)
    arrow_head(draw, (246, 178), (0.85, -0.53), 22, 20, CYAN)
    arrow_head(draw, (166, 234), (-0.85, 0.53), 22, 20, CYAN_DARK)
    image.alpha_composite(layer)


def build(panel: Image.Image, variant: str, out: Path) -> None:
    icon = background().convert("RGBA")
    width = 236 if variant == "panel" else 208
    scale = width / panel.width
    resized = panel.resize((width, round(panel.height * scale)), Image.LANCZOS)
    x = (256 - resized.width) // 2
    y = 18 if variant == "panel" else 14
    mask = rounded_mask(resized.size, 14)
    icon.paste(resized.convert("RGBA"), (x, y), mask)
    draw = ImageDraw.Draw(icon)
    draw.rounded_rectangle((x, y, x + resized.width - 1, y + resized.height - 1), radius=14,
                           outline=CYAN + (180,), width=3)
    if variant == "arrows":
        draw_arrows(icon)
    icon.convert("RGB").save(out, optimize=True)
    print(out, icon.size)


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--shot", required=True, type=Path)
    parser.add_argument("--rect", required=True, type=Path)
    parser.add_argument("--variant", choices=("panel", "arrows"), default="panel")
    parser.add_argument("--out", type=Path, default=BASE / "icon.png")
    args = parser.parse_args()
    meta = json.loads(args.rect.read_text(encoding="utf-8"))
    panel = crop_panel(args.shot, meta)
    panel.save(BASE / f"artifacts/panel-crop-{args.variant}.png")
    build(panel, args.variant, args.out)


if __name__ == "__main__":
    main()
