"""Static preview of the property-row drag handle (NOT an in-game render). Dev tool only."""
from pathlib import Path
from PIL import Image, ImageDraw, ImageFont

ROOT = Path(__file__).resolve().parents[1]
BASE = Path(__file__).resolve().parent / "base-real.png"
S = 2
ROWS = [73, 118, 163, 208]   # name-line centres in the 574x278 crop
CHIP = (77, 184, 255)


def font(size):
    for cand in ("msyh.ttc", "msyhbd.ttc", "simhei.ttf"):
        try:
            return ImageFont.truetype(cand, size)
        except OSError:
            continue
    return ImageFont.load_default()


def plate(d, box, strong=False):
    x0, y0, x1, y1 = box
    d.rounded_rectangle([x0, y0, x1, y1], radius=5,
                        fill=(28, 34, 46, 150 if strong else 80),
                        outline=CHIP + (210,) if strong else (190, 200, 215, 90), width=1)
    cx = (x0 + x1) / 2
    bars = (210, 226, 240, 235) if strong else (198, 210, 224, 165)
    for k in (-4, 0, 4):
        d.line([cx - 5, (y0 + y1) / 2 + k, cx + 5, (y0 + y1) / 2 + k], fill=bars, width=2)


def make(filename, title, mode, kind):
    src = Image.open(BASE).convert("RGBA")
    img = src.resize((src.width * S, src.height * S), Image.LANCZOS)
    canvas = Image.new("RGBA", (img.width, img.height + 70), (18, 22, 30, 255))
    d = ImageDraw.Draw(canvas)
    d.text((20, 16), title, font=font(22), fill=(235, 240, 246, 255))
    canvas.paste(img, (0, 70))
    layer = Image.new("RGBA", canvas.size, (0, 0, 0, 0))
    ld = ImageDraw.Draw(layer)
    for i, cy in enumerate(ROWS):
        hover = mode == "hover"
        show = (not hover) or i == 1
        strong = (hover and i == 1) or (mode == "always" and i == 1)
        if not show:
            continue
        if kind == "c":
            box = (554 * S, (cy - 17) * S, 570 * S, (cy + 17) * S)
        else:
            box = (404 * S, (cy - 10) * S, 424 * S, (cy + 10) * S)
        plate(ld, box, strong)
    canvas = Image.alpha_composite(canvas, layer)
    d = ImageDraw.Draw(canvas)
    if mode == "hover":
        d.text((20, 46), "第 2 行为悬停状态，其余行不显示手柄", font=font(14), fill=(170, 180, 195, 255))
    else:
        d.text((20, 46), "四行均常驻显示；停在该行时手柄变亮", font=font(14), fill=(170, 180, 195, 255))
    out = ROOT / "tools" / filename
    canvas.convert("RGB").save(out, quality=95)
    print(out, canvas.size)


make("preview-handle-a.png", "候选 A：右侧常驻小握把（× 右边留白处；第 2 行为悬停变亮）", "always", "a")
make("preview-handle-b.png", "候选 B：只在悬停该行时显示（第 2 行）", "hover", "a")
make("preview-handle-c.png", "候选 C：贴最右边缘的竖条握把（第 2 行为悬停变亮）", "always", "c")
