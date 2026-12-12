"""Restyle previews composited on the user's real in-game screenshot. Dev tool only."""
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

ROOT = Path(__file__).resolve().parents[1]
BASE = Path(r"C:\Users\Administrator\.dsh\attachments\v1\objects\28\286e895171770ff6caaa7d31d5e6e6904ae1d8f5bfc96722132e9e5972c7cbd8")
OUT_ALWAYS = ROOT / "tools" / "restyle-always.png"
OUT_HOVER = ROOT / "tools" / "restyle-hover.png"

# Zone in this crop: right of the vanilla × button, up to the panel edge, at input-line level.
ZONE = (405, 28, 568, 53)
OLD_CHIP = (472, 14, 536, 74)   # the current build's chip to paint over


def font(size):
    for cand in ("msyh.ttc", "simhei.ttf"):
        try:
            return ImageFont.truetype(cand, size)
        except OSError:
            continue
    return ImageFont.load_default()


def draw_zone(d, strong):
    # Same look as a vanilla input field: dark translucent fill + thin light border.
    d.rounded_rectangle([ZONE[0], ZONE[1], ZONE[2], ZONE[3]], radius=4,
                        fill=(30, 34, 44, 120 if strong else 70),
                        outline=(200, 208, 220, 150 if strong else 90), width=1)
    # three thin muted bars as the drag grip
    cy = (ZONE[1] + ZONE[3]) // 2
    for k in (-6, 0, 6):
        d.rounded_rectangle([ZONE[0] + 12, cy + k - 1, ZONE[2] - 12, cy + k + 1],
                            radius=1, fill=(205, 212, 222, 170 if strong else 110))


def main():
    img = Image.open(BASE).convert("RGBA")
    # paint over the old build's chip with the panel colour sampled beside it
    patch = Image.new("RGBA", (OLD_CHIP[2] - OLD_CHIP[0], OLD_CHIP[3] - OLD_CHIP[1]),
                      img.getpixel((OLD_CHIP[0] - 8, OLD_CHIP[1] + 4)))
    img.paste(patch, (OLD_CHIP[0], OLD_CHIP[1]))
    f_note = font(14)

    for name, strong in (("always", False), ("hover", True)):
        layer = img.copy()
        d = ImageDraw.Draw(layer)
        draw_zone(d, strong)
        if name == "hover":
            d.text((ZONE[0] - 2, ZONE[3] + 4), "（悬停该行时的显示效果）", font=f_note,
                   fill=(230, 235, 242, 255))
        tag = "样式候选：拖动区做成原版输入框同款（" + \
              ("常驻显示）" if name == "always" else "悬停该行时显现）")
        d.text((10, 6), tag, font=f_note, fill=(235, 240, 246, 255))
        out = OUT_ALWAYS if name == "always" else OUT_HOVER
        layer.convert("RGB").save(out, quality=95)
        print(out)


if __name__ == "__main__":
    main()
