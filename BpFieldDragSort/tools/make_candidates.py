"""Candidate previews composited ON the real in-game screenshot (not a self-drawn mock). Dev tool only."""
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

ROOT = Path(__file__).resolve().parents[1]
BASE = Path(r"C:\Users\Administrator\.dsh\attachments\v1\objects\85\85c0b8a72be75cb9b07db73eacd342c88a55ca41b0cf952d6e34f4377e9b8a98")
OUT_A = ROOT / "tools" / "preview-candidate-a.png"
OUT_B = ROOT / "tools" / "preview-candidate-b.png"

ZONE = (398, 556)          # empty block right of the vanilla × / icon buttons
ROWS = [(50, 82), (95, 127), (140, 172), (185, 217)]   # y ranges of the four property rows
HOVER_ROW = 1              # which row demonstrates the hover state


def font(size):
    for cand in ("msyh.ttc", "simhei.ttf"):
        try:
            return ImageFont.truetype(cand, size)
        except OSError:
            continue
    return ImageFont.load_default()


def grip(d, cx, cy, color, r=2, dx=5, dy=6):
    for ox in (-dx, dx):
        for oy in (-dy, 0, dy):
            d.ellipse([(cx + ox - r), (cy + oy - r), (cx + ox + r), (cy + oy + r)], fill=color)


def main():
    base = Image.open(BASE).convert("RGBA")
    f_note = font(15)

    for mode in ("a", "b"):
        img = base.copy()
        overlay = Image.new("RGBA", img.size, (0, 0, 0, 0))
        od = ImageDraw.Draw(overlay)
        for i, (y0, y1) in enumerate(ROWS):
            hover = (i == HOVER_ROW)
            if mode == "a" or hover:  # A: always visible; B: only on the hovered row
                od.rounded_rectangle([ZONE[0], y0 + 3, ZONE[1], y1 - 3], radius=5,
                                     fill=(255, 255, 255, 28 if hover else 16),
                                     outline=(255, 255, 255, 90 if hover else 45), width=1)
                grip(od, (ZONE[0] + ZONE[1]) // 2, (y0 + y1) // 2,
                     (255, 255, 255, 230 if hover else 140))
        img = Image.alpha_composite(img, overlay)
        d = ImageDraw.Draw(img)
        tag = "候选 A：拖动区常驻显示（高亮 + 握把）" if mode == "a" else \
              "候选 B：平时无变化，悬停该行时才显示高亮 + 握把（图中第 2 行为悬停态）"
        d.text((14, 8), tag, font=f_note, fill=(230, 235, 242, 255))
        out = OUT_A if mode == "a" else OUT_B
        img.convert("RGB").save(out, quality=95)
        print(out)


if __name__ == "__main__":
    main()
