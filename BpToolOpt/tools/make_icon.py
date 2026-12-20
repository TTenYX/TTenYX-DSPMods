"""Generate the BpToolOpt icon (user-approved design B2, 2026-12-19).

Composition: dark-teal rounded frame + the real in-game blueprint-file tile
(`blueprint-file-220px`, from DSPGAME_Data/sharedassets0.assets; copy kept in
tools/icon-assets/) as the blueprint sheet, with four function badges inside it:
    top-left  ▼  folding (cyan)        top-right  ⇆  mirror (amber)
    bot-left  ↺  undo/redo (cyan)      bot-right  ✥  drag-move (cyan)

Run: python -X utf8 -B BpToolOpt/tools/make_icon.py
Output: BpToolOpt/icon.png (256x256 RGBA)
"""
from pathlib import Path

from PIL import Image, ImageDraw, ImageFilter, ImageFont

ROOT = Path(__file__).resolve().parents[1]
ASSET = ROOT / "tools" / "icon-assets" / "blueprint-file-220px.png"
OUT = ROOT / "icon.png"
W = 1024
CYAN = (105, 215, 229)
AMBER = (232, 176, 106)
DARK = (11, 39, 49)
SYMBOL_FONT = r"C:\Windows\Fonts\seguisym.ttf"


def base() -> Image.Image:
    img = Image.new("RGBA", (W, W), (9, 27, 34, 255))
    d = ImageDraw.Draw(img)
    for y in range(W):
        t = y / (W - 1)
        c = (int(12 + 8 * (1 - t)), int(37 + 18 * (1 - t)), int(46 + 20 * (1 - t)), 255)
        d.line([(0, y), (W, y)], fill=c)
    d.rounded_rectangle((40, 40, W - 40, W - 40), radius=70, outline=(105, 215, 229, 210), width=10)
    d.rounded_rectangle((64, 64, W - 64, W - 64), radius=50, fill=(20, 52, 64, 255), outline=(62, 112, 126, 255), width=4)
    return img


def tri(d: ImageDraw.ImageDraw, cx: int, cy: int, w: int, h: int, fill, down: bool = True) -> None:
    pts = ([(cx - w // 2, cy - h // 2), (cx + w // 2, cy - h // 2), (cx, cy + h // 2)] if down
           else [(cx - w // 2, cy + h // 2), (cx + w // 2, cy + h // 2), (cx, cy - h // 2)])
    d.polygon(pts, fill=fill)


def draw_symbol(d: ImageDraw.ImageDraw, cx: int, cy: int, kind: str, col, s: float = 1.0) -> None:
    """s = glyph scale relative to the original 84px badge (now badges are 110px)."""
    def P(v: float) -> int:
        return int(round(v * s))
    if kind == "fold":
        tri(d, cx, cy + P(8), P(96), P(76), col + (255,), True)
        tri(d, cx, cy - P(36), P(56), P(36), col + (150,), True)
    elif kind == "mirror":
        d.polygon([(cx - P(20), cy - P(44)), (cx - P(20), cy + P(44)), (cx - P(64), cy)], fill=AMBER + (240,))
        d.polygon([(cx + P(20), cy - P(44)), (cx + P(20), cy + P(44)), (cx + P(64), cy)], fill=AMBER + (240,))
        d.line((cx, cy - P(56), cx, cy + P(56)), fill=(240, 244, 246, 235), width=max(4, P(6)))
    elif kind == "undo":
        f = ImageFont.truetype(SYMBOL_FONT, P(128))
        d.text((cx, cy - P(2)), "↺", font=f, fill=col + (255,), anchor="mm")
    elif kind == "drag":
        L, hw = P(50), P(22)
        d.polygon([(cx, cy - L), (cx + hw, cy - L + P(26)), (cx - hw, cy - L + P(26))], fill=col + (255,))
        d.polygon([(cx, cy + L), (cx + hw, cy + L - P(26)), (cx - hw, cy + L - P(26))], fill=col + (255,))
        d.polygon([(cx - L, cy), (cx - L + P(26), cy - hw), (cx - L + P(26), cy + hw)], fill=col + (255,))
        d.polygon([(cx + L, cy), (cx + L - P(26), cy - hw), (cx + L - P(26), cy + hw)], fill=col + (255,))
        d.rectangle((cx - P(6), cy - L + P(22), cx + P(6), cy + L - P(22)), fill=col + (255,))
        d.rectangle((cx - L + P(22), cy - P(6), cx + L - P(22), cy + P(6)), fill=col + (255,))


def main() -> None:
    img = base()

    # real in-game blueprint tile, centred
    sp = Image.open(ASSET).convert("RGBA")
    tw = 760  # enlarged blueprint tile (was 620) per user request 2026-12-19
    r = tw / sp.width
    sp = sp.resize((tw, int(sp.height * r)), Image.Resampling.LANCZOS)
    px = (W - sp.width) // 2
    py = (W - sp.height) // 2

    sh = Image.new("RGBA", sp.size, (0, 0, 0, 255))
    sh.putalpha(sp.split()[3].point(lambda v: int(v * 0.55)))
    layer = Image.new("RGBA", (W, W), (0, 0, 0, 0))
    layer.paste(sh, (px + 8, py + 12), sh)
    layer = layer.filter(ImageFilter.GaussianBlur(16))
    img = Image.alpha_composite(img, layer)
    img.alpha_composite(sp, (px, py))

    # four function badges inside the tile: fold / mirror / undo / drag.
    # Enlarged with the tile (r 84 -> 110, wider 2x2 spacing) per user request 2026-12-19.
    R = 110
    centers = [(374, 374, CYAN, "fold"), (650, 374, AMBER, "mirror"),
               (374, 650, CYAN, "undo"), (650, 650, CYAN, "drag")]
    glow = Image.new("RGBA", (W, W), (0, 0, 0, 0))
    gd = ImageDraw.Draw(glow)
    for cx, cy, col, _ in centers:
        gd.ellipse((cx - R - 10, cy - R - 10, cx + R + 10, cy + R + 10), fill=col + (70,))
    glow = glow.filter(ImageFilter.GaussianBlur(14))
    img = Image.alpha_composite(img, glow)

    d = ImageDraw.Draw(img)
    for cx, cy, col, kind in centers:
        d.ellipse((cx - R, cy - R, cx + R, cy + R), fill=DARK + (250,), outline=col + (255,), width=12)
        draw_symbol(d, cx, cy, kind, col, R / 84.0)

    img.resize((256, 256), Image.Resampling.LANCZOS).save(OUT)
    print(OUT)


if __name__ == "__main__":
    main()
