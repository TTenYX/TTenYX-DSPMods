"""Game-external static preview for the AutoMiner mineral deposit detail pane.

Design preview only: does not read a save, call Unity, or prove in-game layout.
Coordinates mirror BatchPanelLayout (left table) and DepositMapLayout (right pane)
so the confirmed preview can be transcribed directly into C#.

Outputs:
  docs/previews/deposit-map-beautify-preview.png  (1680x781 full window + native chrome)
  docs/previews/deposit-map-beautify-states.png   (mixed / uncovered / empty states)
"""
from __future__ import annotations

import json
import math
import os
import struct
from functools import lru_cache
from pathlib import Path

from PIL import Image, ImageDraw, ImageFilter, ImageFont

MOD = Path(__file__).resolve().parents[1]
REPO = MOD.parents[1]
CACHE = REPO / ".work" / "autominer-ui-assets"
OUT_DIR = MOD / "docs" / "previews"

S = 2  # supersampling factor

SPRITE_NAMES = [
    "window-trsl-1", "window-trsl-1-sd", "window-border-1", "window-glass-1",
    "window-content-2", "window-content-3", "window-content-4",
    "hex-bg-30", "hex-border-up-30", "sci-fi-deco-1", "panel-8",
    "litter-panel-cc", "dot-btn-0",
]
FONT_NAMES = ["FZCDXJW", "SAIRASB", "SAIRAB", "SAIRAR"]
ICON_NAMES = [
    "iron-vein", "copper-vein", "coal-vein", "stone-vein", "titanium-vein",
    "silicium-vein", "diamond-vein", "fractal-vein", "fireice-vein", "grat-vein",
    "crysrub-vein", "bamboo-vein", "oil-vein", "mag-vein",
    "mining-drill", "mining-drill-mk2", "oil-extractor", "orbital-collector",
    "ore-icon", "mining-icon", "settings-icon", "pin-icon-2", "delete-icon",
]


def ensure_assets() -> dict:
    """Extract original sprites/fonts/icons from local DSP assets if not cached."""
    meta_path = CACHE / "sprite-meta.json"
    needed_meta = set()
    if meta_path.exists():
        needed_meta = set(json.loads(meta_path.read_text(encoding="utf-8")).keys())
    missing_sp = [n for n in SPRITE_NAMES if n not in needed_meta or not (CACHE / "sprites" / f"{n}.png").exists()]
    missing_font = [n for n in FONT_NAMES if not (CACHE / "fonts" / f"{n}.ttf").exists()]
    missing_icon = [n for n in ICON_NAMES if not (CACHE / "icons" / f"{n}.png").exists()]
    if not (missing_sp or missing_font or missing_icon):
        return json.loads(meta_path.read_text(encoding="utf-8"))

    import UnityPy

    game_dir = Path(os.environ.get("DSP_GAME_DIR", r"D:/Program Files (x86)/Steam/steamapps/common/Dyson Sphere Program"))
    data = game_dir / "DSPGAME_Data"
    for sub in ("sprites", "fonts", "icons"):
        (CACHE / sub).mkdir(parents=True, exist_ok=True)
    env = UnityPy.load(str(data / "level0"), str(data / "sharedassets0.assets"), str(data / "resources.assets"))

    meta = json.loads(meta_path.read_text(encoding="utf-8")) if meta_path.exists() else {}
    want_sp = set(SPRITE_NAMES)
    want_font = set(FONT_NAMES)
    want_icon = set(ICON_NAMES)
    for o in env.objects:
        try:
            if o.type.name == "Sprite":
                sp = o.read(check_read=False)
                nm = sp.m_Name
                if nm in want_icon and not (CACHE / "icons" / f"{nm}.png").exists():
                    sp.image.save(CACHE / "icons" / f"{nm}.png")
                elif nm in want_sp and (nm not in meta or not (CACHE / "sprites" / f"{nm}.png").exists()):
                    sp.image.save(CACHE / "sprites" / f"{nm}.png")
                    b = sp.m_Border
                    meta[nm] = {"border": [float(b.x), float(b.y), float(b.z), float(b.w)], "w": sp.image.width, "h": sp.image.height}
            elif o.type.name == "Font":
                f = o.read(check_read=False)
                nm = f.m_Name
                if nm in want_font and not (CACHE / "fonts" / f"{nm}.ttf").exists():
                    (CACHE / "fonts" / f"{nm}.ttf").write_bytes(f.m_FontData)
        except Exception:
            continue
    meta_path.write_text(json.dumps(meta, ensure_ascii=False, indent=2), encoding="utf-8")
    return meta


META = ensure_assets()


@lru_cache(maxsize=512)
def font(size: float, numeric: bool = False) -> ImageFont.FreeTypeFont:
    nm = "SAIRASB" if numeric else "FZCDXJW"
    return ImageFont.truetype(str(CACHE / "fonts" / f"{nm}.ttf"), max(1, round(size * S)))


@lru_cache(maxsize=256)
def sprite_image(name: str, folder: str = "sprites") -> Image.Image:
    return Image.open(CACHE / folder / f"{name}.png").convert("RGBA")


def col(c, alpha_mul: float = 1.0):
    """Accept '#RRGGBB', (r,g,b) or (r,g,b,a) (0..255) -> RGBA tuple."""
    if isinstance(c, str):
        c = c.lstrip("#")
        r, g, b = int(c[0:2], 16), int(c[2:4], 16), int(c[4:6], 16)
        a = 255
    else:
        r, g, b = c[0], c[1], c[2]
        a = c[3] if len(c) > 3 else 255
    return (int(r) & 255, int(g) & 255, int(b) & 255, max(0, min(255, round(a * alpha_mul))))


def tint(im: Image.Image, c) -> Image.Image:
    r, g, b, a = col(c)
    if (r, g, b, a) == (255, 255, 255, 255):
        return im
    ch = im.split()
    return Image.merge("RGBA", (
        ch[0].point(lambda v: v * r // 255),
        ch[1].point(lambda v: v * g // 255),
        ch[2].point(lambda v: v * b // 255),
        ch[3].point(lambda v: v * a // 255),
    ))


def blit(canvas: Image.Image, im: Image.Image, x: float, y: float, w: float, h: float):
    dw, dh = max(1, round(w * S)), max(1, round(h * S))
    out = im.convert("RGBa").resize((dw, dh), Image.Resampling.BICUBIC).convert("RGBA")
    canvas.alpha_composite(out, (round(x * S), round(y * S)))


def draw_simple(canvas: Image.Image, name: str, box, c=(255, 255, 255, 255), folder="sprites"):
    x, y, w, h = box
    im = tint(sprite_image(name, folder), c)
    blit(canvas, im, x, y, w, h)


def draw_icon(canvas: Image.Image, name: str, x: float, y: float, size: float, alpha: float = 1.0, c=(255, 255, 255, 255)):
    im = tint(sprite_image(name, "icons"), (c[0], c[1], c[2], round(255 * alpha)))
    src = im.convert("RGBa")
    # preserveAspect inside size x size
    r = min(size * S / im.width, size * S / im.height)
    dw, dh = max(1, round(im.width * r)), max(1, round(im.height * r))
    out = src.resize((dw, dh), Image.Resampling.LANCZOS).convert("RGBA")
    canvas.alpha_composite(out, (round((x + (size - dw / S) / 2) * S), round((y + (size - dh / S) / 2) * S)))


def draw_sliced(canvas: Image.Image, name: str, box, c=(255, 255, 255, 255), mult: float = 1.0):
    x, y, W, H = box
    im = tint(sprite_image(name), c)
    w, h = im.size
    L, B, R, T = META[name]["border"]
    l, r, t, b = L / mult, R / mult, T / mult, B / mult
    sx = min(1.0, W / max(1e-3, l + r))
    sy = min(1.0, H / max(1e-3, t + b))
    lw, rw, th, bh = l * sx, r * sx, t * sy, b * sy

    def put(sr, dr):
        dx, dy, dw, dh = dr
        if dw < 0.4 or dh < 0.4:
            return
        sl = im.crop((round(sr[0]), round(sr[1]), round(sr[2]), round(sr[3])))
        blit(canvas, sl, x + dx, y + dy, dw, dh)

    put((0, 0, L, T), (0, 0, lw, th))
    put((w - R, 0, w, T), (W - rw, 0, rw, th))
    put((0, h - B, L, h), (0, H - bh, lw, bh))
    put((w - R, h - B, w, h), (W - rw, H - bh, rw, bh))
    if W - lw - rw > 0.4:
        put((L, 0, w - R, T), (lw, 0, W - lw - rw, th))
        put((L, h - B, w - R, h), (lw, H - bh, W - lw - rw, bh))
    if H - th - bh > 0.4:
        put((0, T, L, h - B), (0, th, lw, H - th - bh))
        put((w - R, T, w, h - B), (W - rw, th, rw, H - th - bh))
    put((L, T, w - R, h - B), (lw, th, W - lw - rw, H - th - bh))


def rect(canvas: Image.Image, box, c):
    x, y, w, h = box
    if w <= 0 or h <= 0:
        return
    x0, y0 = round(x * S), round(y * S)
    x1, y1 = round((x + w) * S), round((y + h) * S)
    tw, th = x1 - x0, y1 - y0
    if tw <= 0 or th <= 0:
        return
    tile = Image.new("RGBA", (tw, th), col(c))
    canvas.alpha_composite(tile, (x0, y0))


def hline(canvas: Image.Image, x: float, y: float, w: float, c, thickness: float = 1.0):
    rect(canvas, (x, y, w, thickness), c)


def vline(canvas: Image.Image, x: float, y: float, h: float, c, thickness: float = 1.0):
    rect(canvas, (x, y, thickness, h), c)


def draw_text(canvas: Image.Image, s: str, x: float, y: float, w: float = 0, h: float = 20,
              size: float = 12, c=(255, 255, 255, 225), align: str = "left", numeric: bool | None = None,
              bestfit: tuple | None = None, overflow: bool = False, outline: bool = False) -> float:
    """Draw text inside box (x, y, w, h) top-left origin. Returns drawn font size."""
    if numeric is None:
        numeric = s.isascii() and "×" not in s and "·" not in s
    lo = bestfit[0] if bestfit else size
    hi = bestfit[1] if bestfit else size
    cur = hi
    avail = w * S
    fnt = font(cur, numeric)
    if w > 0 and not overflow:
        while cur > lo and fnt.getlength(s) > avail:
            cur -= 0.5
            fnt = font(cur, numeric)
    rgba = col(c)
    layer = Image.new("RGBA", canvas.size, (0, 0, 0, 0))
    d = ImageDraw.Draw(layer)
    tx = x * S
    if align == "center":
        tx = (x + w / 2) * S
        anchor = "mm"
    elif align == "right":
        tx = (x + w) * S
        anchor = "rm"
    else:
        anchor = "lm"
    ty = (y + h / 2) * S
    # Nudge optical vertical centering slightly for CJK/Saira baseline
    if outline:
        d.text((tx, ty), s, font=fnt, fill=rgba, anchor=anchor, stroke_width=max(1, round(S)), stroke_fill=(0, 0, 0, 210))
    else:
        d.text((tx, ty), s, font=fnt, fill=rgba, anchor=anchor)
    canvas.alpha_composite(layer)
    return cur


# Palette (from AutoMiner NativePanel.cs + original DSP palette)
INK = (255, 255, 255, 225)          # white 0.88
HINT = (255, 255, 255, 166)         # white 0.65
HINT_DIM = (255, 255, 255, 115)
CYAN = (97, 216, 255, 255)          # #61D8FF window glass cyan
ICE = (167, 233, 255, 255)          # #A7E9FF native border cyan
HEADER_BG = (23, 62, 75, 245)       # #173E4B native header band
PROGRESS = (123, 217, 231, 255)     # #7BD9E7
GREEN = (140, 225, 150, 255)        # #8CE196 FullCoverageInk
BLUE = (126, 196, 255, 255)         # #7EC4FF ReuseInk
ORANGE = (255, 177, 103, 255)       # #FFB167 OverlapInk
TIP_ORANGE = (253, 150, 94, 255)    # #FD965E native tip title / accent orange
PENDING_ICON = (158, 209, 255, 242) # MapPendingIconInk (0.62, 0.82, 1.0, 0.95)
BTN_NORMAL = (44, 50, 55, 238)      # native orbitButton normal over glass (#393f44 feel)
BTN_HL = (255, 213, 151, 255)       # cream-orange highlight over glass (#FFD597)
BTN_HL_TEXT = (51, 26, 26, 230)
BTN_TEXT = (255, 255, 255, 205)


# ---------------------------------------------------------------------------
# Simulated game backdrop + native window chrome
# ---------------------------------------------------------------------------

def make_backdrop(w: int, h: int) -> Image.Image:
    bg = Image.new("RGB", (w, h))
    px = bg.load()
    for y in range(h):
        t = y / h
        for x in range(0, w, 4):
            # sky-to-terrain blend with gentle bands
            u = x / w
            if t < 0.38:
                r = int(16 + 26 * t / 0.38 + 8 * u)
                g = int(52 + 48 * t / 0.38 + 12 * u)
                b = int(78 + 42 * t / 0.38)
            else:
                k = (t - 0.38) / 0.62
                r = int(42 + 28 * k + 18 * math.sin(u * 19 + k * 7))
                g = int(68 + 14 * math.sin(u * 13 - k * 9) + 16 * k)
                b = int(52 + 14 * math.cos(u * 17 + k * 5))
            for dx in range(4):
                if x + dx < w:
                    px[x + dx, y] = (max(0, min(255, r)), max(0, min(255, g)), max(0, min(255, b)))
    d = ImageDraw.Draw(bg, "RGBA")
    # distant structures / belts (blurred afterwards to suggest live game scene)
    for i in range(26):
        x = 40 + (i * 137) % (w - 80)
        y = int(h * 0.46) + (i * 53) % int(h * 0.45)
        d.rectangle((x, y, x + 54, y + 14), fill=(185, 160, 90, 120))
        d.rectangle((x + 8, y - 24, x + 34, y), fill=(120, 135, 150, 110))
    d.ellipse((w * 0.62, h * 0.30, w * 0.95, h * 0.62), fill=(255, 230, 170, 55))
    bg = bg.filter(ImageFilter.GaussianBlur(9)).convert("RGBA")
    return bg


def draw_window(canvas: Image.Image, x: float, y: float, w: float, h: float, title: str):
    # Soft drop shadow
    sh = Image.new("RGBA", canvas.size, (0, 0, 0, 0))
    ImageDraw.Draw(sh).rectangle(((x + 4) * S, (y + 8) * S, (x + w + 4) * S, (y + h + 10) * S), fill=(0, 0, 0, 150))
    sh = sh.filter(ImageFilter.GaussianBlur(10 * S))
    canvas.alpha_composite(sh)

    # Frosted backdrop inside window
    ix, iy, iw, ih = round(x * S), round(y * S), round(w * S), round(h * S)
    region = canvas.crop((ix, iy, ix + iw, iy + ih)).filter(ImageFilter.GaussianBlur(9 * S))
    veil = Image.new("RGBA", region.size, (10, 32, 44, 148))
    region = Image.alpha_composite(region, veil)
    canvas.alpha_composite(region, (ix, iy))

    draw_sliced(canvas, "window-trsl-1", (x, y, w, h), (0, 30, 44, 120), mult=1.0)
    draw_sliced(canvas, "window-glass-1", (x + 5, y + 4, w - 10, h - 8), (97, 216, 255, 24), mult=1.0)
    draw_sliced(canvas, "window-border-1", (x, y, w, h), (167, 233, 255, 88), mult=1.0)

    # Header chrome: title, sci-fi deco, gear/pin, close hex button (native icons)
    if title:
        draw_text(canvas, title, x + 24, y + 12, w - 200, 36, 16, (225, 238, 246, 232), bestfit=(14, 16))
        tw = font(16).getlength(title) / S
        draw_simple(canvas, "sci-fi-deco-1", (x + 34 + tw, y + 22, 64, 16), (97, 216, 255, 95))
        draw_icon(canvas, "settings-icon", x + w - 130, y + 21, 20, 0.85, c=(200, 232, 248, 255))
        draw_icon(canvas, "pin-icon-2", x + w - 102, y + 21, 20, 0.85, c=(200, 232, 248, 255))
    draw_simple(canvas, "hex-bg-30", (x + w - 68, y + 16, 30, 30), (14, 34, 48, 220))
    draw_simple(canvas, "hex-border-up-30", (x + w - 68, y + 16, 30, 30), (167, 233, 255, 130))
    draw_icon(canvas, "delete-icon", x + w - 68 + 7, y + 16 + 7, 16, 0.92, c=(225, 242, 252, 255))


# ---------------------------------------------------------------------------
# Left table (UNCHANGED by this task; rendered faithfully from BatchPanelLayout)
# ---------------------------------------------------------------------------

ORE_FILTERS = [
    ("iron-vein", True), ("copper-vein", True), ("coal-vein", True), ("stone-vein", True),
    ("titanium-vein", True), ("silicium-vein", True), ("oil-vein", True), ("diamond-vein", False),
    ("fractal-vein", False), ("grat-vein", False), ("fireice-vein", False), ("crysrub-vein", False),
    ("bamboo-vein", False), ("mag-vein", False),
]

TABLE_ROWS = [
    # kind, type_name, icon, ordinal, total, covered, missing, eff, machines[(kind, n)...], rate
    ("summary", "铁矿脉（3 簇）", "iron-vein", "", 43, 35, 8, 43, [("small", 1), ("large", 3)], "12.4K", False),
    ("detail", "铁矿脉", "iron-vein", 1, 17, 12, 5, 15, [("small", 1), ("large", 2)], "3.96K", True),
    ("detail", "铁矿脉", "iron-vein", 2, 14, 14, 0, 14, [("small", 0), ("large", 1)], "2.64K", False),
    ("detail", "铁矿脉", "iron-vein", 3, 12, 9, 3, 11, [("small", 2), ("large", 0)], "1.85K", False),
    ("summary", "铜矿脉（2 簇）", "copper-vein", "", 31, 26, 5, 29, [("small", 2), ("large", 1)], "8.10K", False),
    ("detail", "铜矿脉", "copper-vein", 1, 16, 14, 2, 16, [("small", 1), ("large", 1)], "4.40K", False),
    ("detail", "铜矿脉", "copper-vein", 2, 15, 12, 3, 13, [("small", 1), ("large", 0)], "3.70K", False),
    ("summary", "煤矿脉（2 簇）", "coal-vein", "", 26, 24, 2, 26, [("small", 2), ("large", 1)], "7.20K", False),
    ("detail", "煤矿脉", "coal-vein", 1, 14, 14, 0, 14, [("small", 1), ("large", 1)], "4.10K", False),
    ("detail", "煤矿脉", "coal-vein", 2, 12, 10, 2, 12, [("small", 1), ("large", 0)], "3.10K", False),
    ("summary", "石矿脉（1 簇）", "stone-vein", "", 21, 21, 0, 23, [("small", 0), ("large", 2)], "6.60K", False),
    ("detail", "石矿脉", "stone-vein", 1, 21, 21, 0, 23, [("small", 0), ("large", 2)], "6.60K", False),
    ("summary", "钛石（2 簇）", "titanium-vein", "", 28, 18, 10, 20, [("small", 1), ("large", 1)], "5.40K", False),
    ("detail", "钛石", "titanium-vein", 1, 15, 12, 3, 14, [("small", 1), ("large", 0)], "3.10K", False),
    ("detail", "钛石", "titanium-vein", 2, 13, 6, 7, 6, [("small", 0), ("large", 0)], "0", False),
    ("summary", "硅石（1 簇）", "silicium-vein", "", 19, 15, 4, 17, [("small", 1), ("large", 0)], "2.90K", False),
    ("detail", "硅石", "silicium-vein", 1, 19, 15, 4, 17, [("small", 1), ("large", 0)], "2.90K", False),
    ("summary", "原油（2 簇）", "oil-vein", "", 14, 14, 0, 14, [("oil", 4)], "6.00K", False),
    ("detail", "原油", "oil-vein", 1, 8, 8, 0, 8, [("oil", 2)], "3.60K", False),
    ("detail", "原油", "oil-vein", 2, 6, 6, 0, 6, [("oil", 2)], "2.40K", False),
]


def draw_button(canvas, x, y, w, h, caption, highlighted=False, size=13, bestfit_min=9):
    if highlighted:
        rect(canvas, (x, y, w, h), (255, 213, 151, 248))
        rect(canvas, (x, y, w, 1), (255, 235, 205, 220))
        draw_text(canvas, caption, x + 2, y, w - 4, h, size, (46, 24, 20, 235),
                  align="center", bestfit=(bestfit_min, size))
    else:
        rect(canvas, (x, y, w, h), (36, 44, 50, 196))
        rect(canvas, (x, y, w, 1), (255, 255, 255, 22))
        rect(canvas, (x, y + h - 1, w, 1), (0, 0, 0, 70))
        draw_text(canvas, caption, x + 2, y, w - 4, h, size, (235, 242, 248, 225),
                  align="center", bestfit=(bestfit_min, size))


def draw_left_table(canvas: Image.Image, wx: float, wy: float, win_w: float, selected_iron2: bool = False):
    body_x = wx + 24
    body_y = wy + 56
    inner = win_w - 48

    # planet title
    draw_text(canvas, "初始星球 · 本地资源批量铺设", body_x, body_y, inner - 120, 24, 16, INK)

    # equipment toolbar
    eq_top = 28
    rect(canvas, (body_x, body_y + eq_top, inner, 36), (0, 0, 0, 142))
    eq_icons = ["mining-drill-mk2", "oil-extractor", "orbital-collector"]
    for i, nm in enumerate(eq_icons):
        tx = body_x + 5 + i * 34
        if i == 0:
            rect(canvas, (tx, body_y + eq_top + 4, 28, 28), (240, 172, 96, 118))
            rect(canvas, (tx, body_y + eq_top + 4, 28, 1), (255, 210, 150, 90))
        else:
            rect(canvas, (tx, body_y + eq_top + 4, 28, 28), (36, 44, 50, 196))
        draw_icon(canvas, nm, tx + 1, body_y + eq_top + 5, 26, 1.0 if i == 0 else 0.76)
    draw_button(canvas, body_x + 115, body_y + eq_top + 4, 92, 28, "批量铺设")
    draw_icon(canvas, "mining-drill", body_x + 221, body_y + eq_top + 4, 28)
    draw_button(canvas, body_x + 253, body_y + eq_top + 4, 152, 28, "密铺当前采矿机")
    draw_button(canvas, body_x + 413, body_y + eq_top + 4, 92, 28, "补齐电网")
    draw_button(canvas, body_x + inner - 178, body_y + eq_top + 4, 176, 28, "自动前往待建造矿机：关", size=13, bestfit_min=9)

    # mineral filter strip
    f_top = body_y + 70
    draw_button(canvas, body_x, f_top, 44.8, 28, "ALL", highlighted=True, size=14)
    for i, (nm, on) in enumerate(ORE_FILTERS):
        tx = body_x + 54.8 + i * 34
        if on:
            rect(canvas, (tx, f_top, 28, 28), (240, 172, 96, 108))
            rect(canvas, (tx, f_top, 28, 1), (255, 210, 150, 90))
        else:
            rect(canvas, (tx, f_top, 28, 28), (26, 26, 26, 170))
        draw_icon(canvas, nm, tx + 1, f_top + 1, 26, 1.0 if on else 0.42)

    sel_y = f_top + 34
    missing_sum = sum(r[6] for r in TABLE_ROWS if r[0] == "summary")
    draw_text(canvas, "矿物种类已选择　7/14", body_x, sel_y, 300, 19, 13, HINT)
    draw_text(canvas, f"未覆盖 {missing_sum}", body_x + 286, sel_y, inner - 286, 19, 13, PROGRESS, align="right")

    # depositSection (starts at DepositTop = 131 in body)
    dep_top = 131
    section_h = 26 + 20 * 24
    rect(canvas, (body_x, body_y + dep_top, 870, section_h), (0, 0, 0, 122))
    # header bar (slightly lifted with native content-4 accent so table head reads cleanly)
    draw_sliced(canvas, "window-content-4", (body_x, body_y + dep_top, 870, 26), (23, 62, 75, 210), mult=1.0)
    hline(canvas, body_x, body_y + dep_top + 25, 870, (167, 233, 255, 38))

    hy = body_y + dep_top
    draw_text(canvas, "矿簇", body_x + 8, hy, 44, 26, 13, HINT)
    draw_button(canvas, body_x + 60, hy + 3, 80, 20, "全部折叠", size=12)
    headers = [
        ("矿脉数量", 212, 268 - 212 - 4, "right", True),
        ("已覆盖矿脉数", 292, 368 - 292 - 4, "right", True),
        ("未覆盖", 392, 448 - 392 - 4, "right", True),
        ("等效开采矿脉数", 472, 560 - 472 - 4, "right", True),
        ("复用矿脉数", 584, 60, "right", False),
        ("矿机数量", 652, 52, "center", False),
        ("理论产量 /min", 716, 88, "right", False),
    ]
    for title, start, tw, al, has_sort in headers:
        draw_text(canvas, title, body_x + start, hy, tw, 26, 12, HINT, align=al, bestfit=(10, 12))
        if has_sort:
            sx = start + tw + 4
            rect(canvas, (body_x + sx, hy + 4, 16, 18), (44, 60, 72, 215))
            draw_text(canvas, "↕", body_x + sx, hy + 4, 16, 18, 11, (220, 235, 245, 220), align="center")

    # rows
    row_x = body_x
    row_w = 870 - 14
    icon_map = {"small": "mining-drill", "large": "mining-drill-mk2", "oil": "oil-extractor"}
    for idx, (kind, name, ic, ordinal, total, covered, missing, eff, mach, rate, sel) in enumerate(TABLE_ROWS):
        ry = hy + 26 + idx * 24
        if kind == "summary":
            rect(canvas, (row_x, ry, row_w, 24), (255, 255, 255, 23))
            hline(canvas, row_x, ry, row_w, (0, 0, 0, 92))
            hline(canvas, row_x, ry + 23, row_w, (0, 0, 0, 92))
            rect(canvas, (row_x + 3, ry + 2, 18, 20), (48, 64, 78, 235))
            draw_text(canvas, "▼", row_x + 3, ry + 2, 18, 20, 10, INK, align="center")
            icon_x, name_x, name_w = 24, 48, 154
            draw_icon(canvas, ic, row_x + icon_x, ry + 3, 18)
            draw_text(canvas, name, row_x + name_x, ry, name_w, 24, 14, INK, numeric=False, bestfit=(11, 14), overflow=True)
        else:
            is_sel = (ordinal == 1 and name == "铁矿脉" and not selected_iron2) or (selected_iron2 and name == "铁矿脉" and ordinal == 2)
            if is_sel:
                rect(canvas, (row_x, ry, row_w, 24), (46, 82, 105, 245))
                rect(canvas, (row_x, ry, 3, 24), PROGRESS)
            else:
                rect(canvas, (row_x, ry, row_w, 24), (0, 0, 0, 51))
            icon_x, name_x, name_w = 44, 68, 144
            draw_text(canvas, "#" + str(ordinal).zfill(2), row_x + 4, ry, 40 - 4, 24, 11, HINT, align="right")
            draw_icon(canvas, ic, row_x + icon_x, ry + 3, 18)
            draw_text(canvas, name, row_x + name_x, ry, name_w, 24, 14, INK)

        reused = eff - covered
        nums = [
            (str(total), GREEN if covered == total else INK, 264),
            (str(covered), GREEN if covered == total else INK, 364),
            (str(missing), ORANGE if missing > 0 else HINT, 444),
            (str(eff), ORANGE if eff != covered else INK, 556),
            (str(reused), BLUE if reused > 0 else INK, 644),
        ]
        # Reuse column ends at 584+60=644
        for txt, cc, end in nums:
            draw_text(canvas, txt, row_x + end - 52, ry, 52, 24, 14, cc, align="right")

        # machine badges (same positions as NativePanel.BindMining)
        d_small = dict(mach).get("small", 0)
        d_large = dict(mach).get("large", 0)
        d_oil = dict(mach).get("oil", 0)
        right_m = 652 + 52 - 26
        if d_small > 0 or d_oil > 0:
            sx = 652 if d_large > 0 else right_m
            nm = "mining-drill" if d_small > 0 else "oil-extractor"
            cnt = d_small if d_small > 0 else d_oil
            draw_icon(canvas, nm, row_x + sx, ry + 2, 18)
            if cnt > 1:
                draw_text(canvas, str(cnt), row_x + sx, ry + 11, 24, 12, 10, (255, 255, 255, 255), align="right", outline=True)
        if d_large > 0:
            draw_icon(canvas, "mining-drill-mk2", row_x + right_m, ry + 2, 18)
            if d_large > 1:
                draw_text(canvas, str(d_large), row_x + right_m, ry + 11, 24, 12, 10, (255, 255, 255, 255), align="right", outline=True)

        draw_text(canvas, rate, row_x + 716, ry, 88, 24, 13, INK, align="right")
        # locate button (native navigate icon: simple target crosshair)
        if kind == "detail":
            lx = row_x + row_w - 8 - 22
            rect(canvas, (lx, ry + 1, 22, 22), (44, 62, 78, 220))
            draw_text(canvas, "◎", lx, ry + 1, 22, 22, 13, (190, 228, 248, 230), align="center")

    # footer below depositSection: mode + status + progress (SummaryTop = 645)
    foot_y = body_y + 645
    draw_text(canvas, "补铺 · 保留已有设备", body_x, foot_y, 600, 22, 13, HINT)
    draw_text(canvas, "就绪 · 单击明细行查看右侧矿簇形状与覆盖（仅读，不施工）", body_x, foot_y + 26, 740, 34, 13, INK)


# ---------------------------------------------------------------------------
# Right detail pane — DepositMapLayout spec (shared with C# implementation)
# ---------------------------------------------------------------------------

LAYOUT = dict(
    header_h=50, plot_top=58, plot_x=16, plot_margin=16,
    pad_left=34, pad_right=72, pad_top=26, pad_bottom=54,
)


def nice_grid_step(scale: float) -> float:
    for s in (0.5, 1, 2, 5, 10, 20, 50, 100):
        if s * scale >= 38:
            return s
    return 100.0


def nice_bar_meters(scale: float) -> float:
    for m in (1, 2, 5, 10, 20, 50):
        if m * scale >= 42:
            return m
    return 50.0


def fit_projection(min_x, max_x, min_y, max_y, mw, mh):
    span_x = max(0.001, max_x - min_x)
    span_y = max(0.001, max_y - min_y)
    avail_w = mw - LAYOUT["pad_left"] - LAYOUT["pad_right"]
    avail_h = mh - LAYOUT["pad_top"] - LAYOUT["pad_bottom"]
    scale = max(0.5, min(min(avail_w / span_x, avail_h / span_y), 20.0))
    cx, cy = (min_x + max_x) * 0.5, (min_y + max_y) * 0.5
    left_avail = LAYOUT["pad_left"] + (avail_w - span_x * scale) * 0.5
    top_avail = LAYOUT["pad_top"] + (avail_h - span_y * scale) * 0.5
    ox = left_avail - min_x * scale
    oy = top_avail + max_y * scale
    return scale, lambda x, y: (ox + x * scale, oy - y * scale)


def make_main_cluster():
    # 17 nodes: 12 built (green), 3 pending-only (blue), 2 uncovered (orange)
    # Positions spaced so plot markers never collide with miner rings at fitted scale.
    coords = [
        (-12.5, 5.5), (-9.5, 8.2), (-6.2, 9.0), (-2.8, 9.4), (0.8, 9.0), (4.2, 7.6),
        (-13.5, 2.0), (-10.2, 4.4), (-6.8, 5.0), (-3.6, 5.2), (-0.2, 5.6), (3.4, 4.8),
        (5.4, 1.2), (11.5, 0.8), (12.2, -3.6), (-4.6, -2.2), (0.6, -2.6),
    ]
    state_by_idx = {
        0: 2, 1: 2, 2: 2, 3: 2, 4: 2, 5: 2,
        6: 2, 7: 2, 8: 2, 9: 2, 10: 2, 11: 1,
        12: 1, 13: 1, 14: 0, 15: 2, 16: 0,
    }
    nodes = [(x, y, state_by_idx[i]) for i, (x, y) in enumerate(coords)]
    miners = [
        # kind ('large'/'small'/'oil'), built, funded, bound, x, y
        ("large", True, True, 8, -8.2, 3.0),
        ("large", True, True, 7, 1.2, 3.0),
        ("small", True, True, 4, -3.4, 1.2),
        ("large", False, True, 6, 8.8, 3.4),     # funded pending large
        ("small", False, False, 3, 8.8, -4.8),   # unfunded pending small (bottom-right)
        ("small", False, True, 2, -10.8, -4.4),  # funded pending small (bottom-left)
    ]
    return nodes, miners


def draw_pane_frame(canvas: Image.Image, px: float, py: float, pw: float, ph: float):
    """Outer right-pane container: native cut-corner panel (window-content-2) instead of flat black."""
    draw_sliced(canvas, "window-content-2", (px, py, pw, ph), (11, 30, 43, 222), mult=1.5)
    # subtle inner hairline rim
    rim = (167, 233, 255, 28)
    hline(canvas, px + 6, py, pw - 12, rim)
    hline(canvas, px + 6, py + ph - 1, pw - 12, rim)
    vline(canvas, px, py + 6, ph - 12, rim)
    vline(canvas, px + pw - 1, py + 6, ph - 12, rim)


def draw_pane(canvas: Image.Image, px: float, py: float, pw: float, ph: float, spec: dict):
    draw_pane_frame(canvas, px, py, pw, ph)

    kind = spec["mode"]  # 'mixed' | 'uncovered' | 'empty'
    has_row = kind != "empty"
    nodes = spec.get("nodes", [])
    miners = spec.get("miners", [])

    # ---- Header band (0..50) ----
    hh = LAYOUT["header_h"]
    draw_sliced(canvas, "window-content-2", (px, py, pw, hh), HEADER_BG, mult=2.0)
    hline(canvas, px, py, pw, (97, 216, 255, 70))
    rect(canvas, (px, py + 8, 3, hh - 16), (123, 217, 231, 240))
    hline(canvas, px, py + hh - 1, pw, (167, 233, 255, 42))

    if has_row:
        icon = spec.get("icon", "iron-vein")
        draw_icon(canvas, icon, px + 16, py + 10, 26)
        draw_text(canvas, spec["title"], px + 50, py + 4, pw - 50 - 116, 27, 16, INK, bestfit=(12, 16), overflow=True)
        # count tag: native cut-corner label block (window-content-4)
        tag_w = 94
        draw_sliced(canvas, "window-content-4", (px + pw - 16 - tag_w, py + 8, tag_w, 22), (14, 42, 58, 245), mult=1.0)
        draw_text(canvas, spec["count_text"], px + pw - 16 - tag_w, py + 8, tag_w, 22, 12, ICE, align="center", bestfit=(10, 12))
        span_note = spec.get("sub", "")
        sub_w = pw - 50 - 104
        draw_text(canvas, span_note, px + 50, py + 30, sub_w, 17, 11, HINT, bestfit=(9, 11))
    else:
        draw_text(canvas, "矿簇详情", px + 16, py + 4, pw - 100, 27, 16, INK)
        draw_text(canvas, "矿簇切平面形状与三态覆盖预览", px + 16, py + 31, pw - 110, 16, 11, HINT)
    if pw >= 480:
        draw_simple(canvas, "sci-fi-deco-1", (px + pw - 16 - 64, py + 32, 64, 16), (97, 216, 255, 105))

    # ---- Plot ----
    map_h = max(240.0, min(ph - 280.0, 520.0))
    plot_x, plot_y = px + 16, py + LAYOUT["plot_top"]
    mw, mh = pw - 32, map_h
    rect(canvas, (plot_x, plot_y, mw, mh), (6, 19, 30, 245))

    def mx(x):
        return plot_x + x

    def my(y):
        return plot_y + y

    if has_row and nodes:
        xs = [n[0] for n in nodes] + [m[4] for m in miners]
        ys = [n[1] for n in nodes] + [m[5] for m in miners]
        min_x, max_x, min_y, max_y = min(xs), max(xs), min(ys), max(ys)
        span_x, span_y = max_x - min_x, max_y - min_y
        scale, proj = fit_projection(min_x, max_x, min_y, max_y, mw, mh)
        # grid lines (minor + major + origin cross)
        step_m = nice_grid_step(scale)
        step_px = step_m * scale
        minor_px = step_px * 0.5
        # compute origin projection
        ox, oy = proj(0.0, 0.0)
        if minor_px >= 22:
            gx = (ox % minor_px)
            while gx < mw:
                if abs((gx - ox) % step_px) > 1.2 and abs((gx - ox) % step_px - step_px) > 1.2:
                    vline(canvas, mx(gx), my(1), mh - 2, (97, 216, 255, 11))
                gx += minor_px
            gy = (oy % minor_px)
            while gy < mh - 20:
                if abs((gy - oy) % step_px) > 1.2 and abs((gy - oy) % step_px - step_px) > 1.2:
                    hline(canvas, mx(1), my(gy), mw - 2, (97, 216, 255, 11))
                gy += minor_px
        gx = (ox % step_px)
        ticks_x = []
        while gx < mw:
            vline(canvas, mx(gx), my(1), mh - 2, (97, 216, 255, 25))
            ticks_x.append(gx)
            gx += step_px
        gy = (oy % step_px)
        while gy < mh - 20:
            hline(canvas, mx(1), my(gy), mw - 2, (97, 216, 255, 25))
            # left inner tick mark
            rect(canvas, (mx(1), my(gy), 4, 1.2), (167, 233, 255, 62))
            gy += step_px
        # origin cross axes (local 0,0 reference)
        if 1 < ox < mw - 1:
            vline(canvas, mx(ox), my(1), mh - 22, (167, 233, 255, 48), 1.2)
        if 1 < oy < mh - 22:
            hline(canvas, mx(1), my(oy), mw - 2, (167, 233, 255, 48), 1.2)

        # Plot frame hairline + crisp cyan corner brackets (scanner viewport feel)
        hline(canvas, plot_x, plot_y, mw, (167, 233, 255, 70))
        hline(canvas, plot_x, plot_y + mh - 1, mw, (167, 233, 255, 45))
        vline(canvas, plot_x, plot_y, mh, (167, 233, 255, 70))
        vline(canvas, plot_x + mw - 1, plot_y, mh, (167, 233, 255, 70))
        bk = (97, 216, 255, 185)
        for (bx, by, sx, sy) in [
            (plot_x, plot_y, 1, 1), (plot_x + mw, plot_y, -1, 1),
            (plot_x, plot_y + mh, 1, -1), (plot_x + mw, plot_y + mh, -1, -1),
        ]:
            hline(canvas, bx if sx > 0 else bx - 11, by if sy > 0 else by - 2, 11, bk, 2)
            vline(canvas, bx if sx > 0 else bx - 2, by if sy > 0 else by - 11, 11, bk, 2)

        # Bottom ruler band (inside plot, 20px)
        ruler_y = mh - 20
        rect(canvas, (mx(1), my(ruler_y), mw - 2, 19), (5, 15, 25, 245))
        hline(canvas, mx(1), my(ruler_y), mw - 2, (167, 233, 255, 36))
        bar_m = nice_bar_meters(scale)
        bar_px = bar_m * scale
        rect(canvas, (mx(12), my(ruler_y + 12), bar_px, 2), (225, 244, 255, 220))
        rect(canvas, (mx(12), my(ruler_y + 8), 2, 7), (225, 244, 255, 220))
        rect(canvas, (mx(12 + bar_px - 2), my(ruler_y + 8), 2, 7), (225, 244, 255, 220))
        scale_txt = f"{bar_m:g} m"
        draw_text(canvas, scale_txt, mx(12 + bar_px + 6), my(ruler_y + 1), 48, 17, 11, INK, numeric=True)
        scale_right = 12 + bar_px + 6 + max(24, font(11, True).getlength(scale_txt) / S)

        # metric tick labels on ruler (world local X metres)
        last_drawn_gx = -1000.0
        for gx in ticks_x:
            if gx < scale_right + 22 or gx > mw - 66:
                continue
            if gx - last_drawn_gx < 32:
                continue
            wx_m = (gx - ox) / scale
            lbl = f"{wx_m:.0f}" if abs(wx_m - round(wx_m)) < 0.05 else f"{wx_m:.1f}"
            draw_text(canvas, lbl, mx(gx - 20), my(ruler_y + 1), 40, 17, 10, (167, 233, 255, 165), align="center", numeric=True)
            last_drawn_gx = gx
        draw_text(canvas, "m", mx(mw - 26), my(ruler_y + 1), 20, 17, 10, HINT_DIM, align="right", numeric=True)

        # North compass badge (hexagon + arrow)
        nx, ny = mw - 43, 9
        draw_text(canvas, "▲", mx(nx), my(ny), 30, 12, 10, CYAN, align="center")
        draw_simple(canvas, "hex-bg-30", (mx(nx), my(ny + 13), 30, 30), (10, 34, 50, 248))
        draw_simple(canvas, "hex-border-up-30", (mx(nx), my(ny + 13), 30, 30), (167, 233, 255, 215))
        draw_text(canvas, "N", mx(nx), my(ny + 13), 30, 30, 12, INK, align="center", numeric=True)

        # Vein points: draw order uncovered -> pending -> built; halo + shadow + core
        state_colors = {0: ORANGE, 1: BLUE, 2: GREEN}
        for st in (0, 1, 2):
            for (nx0, ny0, ns) in nodes:
                if ns != st:
                    continue
                px0, py0 = proj(nx0, ny0)
                cc = state_colors[ns]
                # soft halo
                draw_glow_dot(canvas, mx(px0), my(py0), 26, (cc[0], cc[1], cc[2], 42))
                # dark seat + bright core
                dot_circle(canvas, mx(px0), my(py0), 7.6, (3, 12, 20, 248))
                dot_circle(canvas, mx(px0), my(py0), 5.4, cc)
                # tiny specular highlight on core for crispness
                dot_circle(canvas, mx(px0 - 1.2), my(py0 - 1.2), 1.8, (255, 255, 255, 85))

        # Miners (draw after veins so icons stay legible)
        miner_icon = {"large": "mining-drill-mk2", "oil": "oil-extractor", "small": "mining-drill"}
        for (mk, built, funded, bound, lx, ly) in miners:
            px0, py0 = proj(lx, ly)
            disc = 44 if mk == "large" else 38
            ring_c = GREEN if built else BLUE
            dot_circle(canvas, mx(px0), my(py0), disc * 0.465, (6, 20, 31, 248))
            draw_simple(canvas, "panel-8", (mx(px0 - disc / 2), my(py0 - disc / 2), disc, disc), ring_c)
            icon_size = 26 if mk == "large" else 23 if mk == "oil" else 21
            draw_icon(canvas, miner_icon[mk], mx(px0 - icon_size / 2), my(py0 - icon_size / 2), icon_size,
                      1.0 if built else 0.95, c=(255, 255, 255, 255) if built else PENDING_ICON)
    else:
        # Empty-state grid backdrop (fixed decorative step)
        step = 36
        for gx in range(18, int(mw) - 10, step):
            vline(canvas, mx(gx), my(1), mh - 2, (97, 216, 255, 16))
        for gy in range(18, int(mh) - 10, step):
            hline(canvas, mx(1), my(gy), mw - 2, (97, 216, 255, 16))
        hline(canvas, plot_x, plot_y, mw, (167, 233, 255, 70))
        hline(canvas, plot_x, plot_y + mh - 1, mw, (167, 233, 255, 45))
        vline(canvas, plot_x, plot_y, mh, (167, 233, 255, 70))
        vline(canvas, plot_x + mw - 1, plot_y, mh, (167, 233, 255, 70))
        # Center hex badge + primary + secondary hint on a quiet backdrop plate
        ccx, ccy = mw * 0.5, mh * 0.44
        plate_w = min(mw - 48, 430)
        draw_sliced(canvas, "window-content-2", (mx((mw - plate_w) / 2), my(ccy - 46), plate_w, 132), (10, 28, 42, 232), mult=2.0)
        draw_simple(canvas, "hex-bg-30", (mx(ccx - 23), my(ccy - 36), 46, 46), (16, 48, 68, 245))
        draw_simple(canvas, "hex-border-up-30", (mx(ccx - 23), my(ccy - 36), 46, 46), (167, 233, 255, 150))
        draw_icon(canvas, "ore-icon", mx(ccx - 15), my(ccy - 28), 30, 0.85, c=(167, 233, 255, 255))
        draw_text(canvas, spec.get("empty_main", "没有匹配的矿簇"), mx(16), my(ccy + 14), mw - 32, 26, 15, (255, 255, 255, 220), align="center")
        draw_text(canvas, "单击左侧矿簇明细行，查看切平面形状与三态覆盖", mx(16), my(ccy + 44), mw - 32, 22, 12, HINT, align="center")

    # ---- Legend (below plot) ----
    plot_bottom = plot_y + map_h
    legend_y = plot_bottom + 10
    if has_row:
        legend_items = [
            (16, GREEN, "已建覆盖", 58),
            (104, BLUE, "仅待建覆盖", 68),
            (204, ORANGE, "无矿机覆盖", 68),
        ]
        for lx, cc, label, lw in legend_items:
            dot_circle(canvas, px + lx + 4.5, legend_y + 10, 4.5, cc)
            draw_text(canvas, label, px + lx + 14, legend_y, lw, 20, 12, (255, 255, 255, 212), bestfit=(11, 12))
        if pw >= 420:
            draw_text(canvas, "悬停查看明细", px + pw - 16 - 96, legend_y, 96, 20, 12, HINT, align="right")

        # ---- 3 stat cards ----
        cards_y = legend_y + 28
        card_h = 50
        gap = 8
        card_w = (pw - 32 - 2 * gap) / 3.0
        total = len(nodes)
        b_count = sum(1 for n in nodes if n[2] == 2)
        p_count = sum(1 for n in nodes if n[2] == 1)
        u_count = sum(1 for n in nodes if n[2] == 0)
        cards = [
            ("已建覆盖", b_count, GREEN, "Built"),
            ("仅待建覆盖", p_count, BLUE, "Pending"),
            ("无矿机覆盖", u_count, ORANGE, "Uncovered"),
        ]
        for i, (label, val, cc, _) in enumerate(cards):
            cx = px + 16 + i * (card_w + gap)
            draw_sliced(canvas, "window-content-2", (cx, cards_y, card_w, card_h), (16, 40, 56, 245), mult=2.4)
            # subtle top highlight + state left bar
            hline(canvas, cx + 6, cards_y, card_w - 12, (167, 233, 255, 22))
            rect(canvas, (cx + 6, cards_y + 9, 2, card_h - 18), (cc[0], cc[1], cc[2], 230))
            draw_text(canvas, label, cx + 14, cards_y + 4, card_w - 20, 17, 12, HINT, bestfit=(10, 12), overflow=True)
            # number + share
            num_w = max(40.0, card_w - 84)
            draw_text(canvas, str(val), cx + 14, cards_y + 21, num_w, 27, 22, cc, numeric=True, overflow=True)
            if total > 0:
                pct = round(val * 100.0 / total)
                draw_text(canvas, f"{pct}%", cx + card_w - 66, cards_y + 27, 54, 19, 11, HINT, align="right", numeric=True)

        # ---- Stacked share bar ----
        stack_y = cards_y + 57
        track_w = pw - 32
        rect(canvas, (px + 16, stack_y, track_w, 4), (0, 0, 0, 95))
        if total > 0:
            x_cursor = 0.0
            segs = [(b_count, GREEN), (p_count, BLUE), (u_count, ORANGE)]
            # avoid tiny rounding gaps: allocate proportionally
            widths = [round(track_w * c / total, 2) for c, _ in segs]
            diff = round(track_w - sum(widths), 2)
            widths[0] = round(widths[0] + diff, 2)
            for (cnt, cc), w_seg in zip(segs, widths):
                if w_seg <= 0.4:
                    continue
                rect(canvas, (px + 16 + x_cursor, stack_y, w_seg, 4), cc)
                x_cursor += w_seg

        # ---- Note explaining table vs right-pane missing口径 ----
        note_y = stack_y + 11
        draw_text(canvas, f"左表「未覆盖 {total - b_count}」= 仅待建 {p_count} + 无矿机 {u_count}",
                  px + 16, note_y, pw - 32, 18, 12, HINT, bestfit=(10, 12), overflow=True)

        div_y = note_y + 23
        hline(canvas, px + 16, div_y, pw - 32, (167, 233, 255, 38))

        # ---- Two miner summary rows with fixed 3 slots ----
        small_b = sum(1 for m in miners if m[0] == "small" and m[1])
        large_b = sum(1 for m in miners if m[0] == "large" and m[1])
        oil_b = sum(1 for m in miners if m[0] == "oil" and m[1])
        small_p = sum(1 for m in miners if m[0] == "small" and not m[1])
        large_p = sum(1 for m in miners if m[0] == "large" and not m[1])
        oil_p = sum(1 for m in miners if m[0] == "oil" and not m[1])
        miner_icon_names = ["mining-drill", "mining-drill-mk2", "oil-extractor"]
        row1_y = div_y + 7
        row2_y = row1_y + 26
        draw_text(canvas, "已建矿机", px + 16, row1_y, 50, 24, 12, HINT, bestfit=(10, 12), overflow=True)
        draw_text(canvas, "待建矿机", px + 16, row2_y, 50, 24, 12, HINT, bestfit=(10, 12), overflow=True)
        for r_i, (ry, counts) in enumerate([(row1_y, [small_b, large_b, oil_b]), (row2_y, [small_p, large_p, oil_p])]):
            for s_i, cnt in enumerate(counts):
                sx = px + 68 + s_i * 50
                on = cnt > 0
                icon_alpha = 1.0 if on else 0.24
                draw_icon(canvas, miner_icon_names[s_i], sx, ry + 3, 18, icon_alpha,
                          c=(255, 255, 255, 255) if r_i == 0 else PENDING_ICON)
                draw_text(canvas, f"×{cnt}", sx + 19, ry, 29, 24, 12,
                          INK if on else (255, 255, 255, 112), numeric=False)
        # right aligned output & note (single text like existing mapRate, keeps test fields stable)
        rate_str = spec.get("rate_text", "已建理论产量  3.96K/min")
        r_right_w = 200
        draw_text(canvas, rate_str, px + pw - 16 - r_right_w, row1_y, r_right_w, 24, 13, INK,
                  align="right", bestfit=(10, 13), overflow=True)
        draw_text(canvas, "不计入左表覆盖与产量", px + pw - 16 - r_right_w, row2_y, r_right_w, 24, 11,
                  (255, 255, 255, 130), align="right", bestfit=(9, 11))

    # ---- Bottom hint (always visible, keeps breathing room from frame) ----
    hint_y = row2_y + 28 if has_row else (plot_bottom + 190)
    draw_text(canvas, "单击左侧矿簇切换 · 图中矿机为实际位置", px + 16, hint_y, pw - 32, 18, 12,
              (255, 255, 255, 148), bestfit=(10, 12), overflow=True)


@lru_cache(maxsize=128)
def glow_sprite(diameter_px: int, rgba):
    r = diameter_px // 2
    im = Image.new("RGBA", (diameter_px * 2, diameter_px * 2), (0, 0, 0, 0))
    d = ImageDraw.Draw(im)
    cx = diameter_px
    for rr in range(r, 0, -1):
        k = 1.0 - rr / max(1, r)
        a = int(rgba[3] * (k ** 1.6))
        d.ellipse((cx - rr, cx - rr, cx + rr, cx + rr), fill=(rgba[0], rgba[1], rgba[2], a))
    return im


def draw_glow_dot(canvas: Image.Image, cx: float, cy: float, size: float, rgba):
    im = Image.new("RGBA", (round(size * S), round(size * S)), (0, 0, 0, 0))
    d = ImageDraw.Draw(im)
    R = im.width / 2
    for i in range(12):
        rr = R * (1 - i / 12)
        a = int(rgba[3] * ((i + 1) / 12) ** 1.4 * 0.32)
        d.ellipse((R - rr, R - rr, R + rr, R + rr), fill=(rgba[0], rgba[1], rgba[2], min(255, a * 3)))
    canvas.alpha_composite(im, (round(cx * S - R), round(cy * S - R)))


def dot_circle(canvas: Image.Image, cx: float, cy: float, radius: float, c):
    r = radius * S
    pad = 4
    side = int(math.ceil(2 * r)) + pad * 2
    tile = Image.new("RGBA", (side, side), (0, 0, 0, 0))
    d = ImageDraw.Draw(tile)
    ctr = side / 2.0
    d.ellipse((ctr - r, ctr - r, ctr + r, ctr + r), fill=col(c))
    canvas.alpha_composite(tile, (round(cx * S - ctr), round(cy * S - ctr)))


def draw_tooltip(canvas: Image.Image, x: float, y: float, title: str, body: str, w: float = 276):
    h = 66
    sh = Image.new("RGBA", canvas.size, (0, 0, 0, 0))
    ImageDraw.Draw(sh).rectangle(((x + 3) * S, (y + 5) * S, (x + w + 3) * S, (y + h + 5) * S), fill=(0, 0, 0, 140))
    sh = sh.filter(ImageFilter.GaussianBlur(5 * S))
    canvas.alpha_composite(sh)
    draw_sliced(canvas, "window-content-2", (x, y, w, h), (10, 22, 32, 248), mult=2.0)
    # native tooltip cyan rim (thin, subtle)
    hline(canvas, x + 6, y, w - 12, (167, 233, 255, 55))
    hline(canvas, x + 6, y + h - 1, w - 12, (167, 233, 255, 55))
    vline(canvas, x, y + 6, h - 12, (167, 233, 255, 55))
    vline(canvas, x + w - 1, y + 6, h - 12, (167, 233, 255, 55))
    rect(canvas, (x, y, 3, h), (253, 150, 94, 210))
    draw_text(canvas, title, x + 14, y + 7, w - 26, 24, 14, TIP_ORANGE, bestfit=(12, 14))
    draw_text(canvas, body, x + 14, y + 33, w - 26, 24, 12, (255, 255, 255, 200), bestfit=(10, 12), overflow=True)


def render_main():
    W, H = 1880, 1140
    canvas = make_backdrop(W * S, H * S)
    win_w, win_h = 1680, 781
    wx, wy = (W - win_w) / 2, 92

    draw_text(canvas, "AutoMiner · 矿簇形状与覆盖详情", 64, 24, W - 128, 36, 24, (235, 246, 252, 245), numeric=False)
    draw_text(canvas, "游戏外静态预览（非 Unity／游戏内渲染） · 示例数据 · 图标 / 窗框 / 字体取自游戏内建资源",
              64, 60, W - 128, 24, 13, (185, 214, 232, 220))

    draw_window(canvas, wx, wy, win_w, win_h, "AutoMiner · 批量铺设")
    draw_left_table(canvas, wx, wy, win_w)

    # Right pane at body (TableWidth + 18 = 888, DepositTop = 131)
    pane_pw = 744
    pane_ph = 594
    px = wx + 24 + 870 + 18
    py = wy + 56 + 131

    nodes, miners = make_main_cluster()
    xs = [n[0] for n in nodes] + [m[4] for m in miners]
    ys = [n[1] for n in nodes] + [m[5] for m in miners]
    span_x, span_y = max(xs) - min(xs), max(ys) - min(ys)
    spec = {
        "mode": "mixed",
        "nodes": nodes,
        "miners": miners,
        "icon": "iron-vein",
        "title": "铁矿脉 #01",
        "count_text": f"{len(nodes)} 个矿点",
        "sub": f"切平面投影 · 上北下南 · 范围 {span_x:.1f} × {span_y:.1f} m",
        "rate_text": "已建理论产量  3.96K/min",
    }
    draw_pane(canvas, px, py, pane_pw, pane_ph, spec)

    # Footer strip below window: hover examples + width rule notes
    fy = wy + win_h + 34
    draw_text(canvas, "悬停提示示例（原生 UIButtonTip 样式：橙色标题 + 正文）", 64, fy, 700, 22, 13, (200, 226, 242, 235))
    draw_tooltip(canvas, 64, fy + 30, "仅待建覆盖", "铁矿脉 #01 · 仅被待建矿机引用", w=288)
    draw_tooltip(canvas, 370, fy + 30, "大型采矿机 · 待建（未供料）", "绑定 3 个矿点 · 铁矿脉 #01", w=320)
    draw_tooltip(canvas, 708, fy + 30, "无矿机覆盖", "铁矿脉 #01 · 未被任何矿机引用", w=288)

    # Right side of footer: width rule summary card (content-only wording)
    rx = 1040
    draw_sliced(canvas, "window-content-2", (rx, fy + 30, W - rx - 64, 118), (12, 32, 46, 235), mult=1.5)
    rect(canvas, (rx, fy + 30, 3, 118), (97, 216, 255, 200))
    draw_text(canvas, "窗口宽度自适应规则（保持不变）", rx + 18, fy + 38, W - rx - 100, 24, 14, ICE)
    notes = [
        "宽屏：窗宽上限 1680 = 左表 870 + 间距 18 + 右栏 744（本图）",
        "1600 屏：窗宽 1544 → 右栏自适应 608（详见多状态图）",
        "窄屏回退：屏宽不足时回退 918 单栏；气巨资源页隐藏右栏",
        "只读预览：单击左表明细行切换选中簇，不提供额外操作按钮",
    ]
    for i, line in enumerate(notes):
        draw_text(canvas, line, rx + 18, fy + 64 + i * 20, W - rx - 100, 20, 12, (220, 236, 246, 215))

    draw_text(canvas, "未画近似覆盖圈（矿机真实覆盖为圆/环形判定，避免误导）；左表「未覆盖」口径仍为已建矿机覆盖。",
              64, H - 36, W - 128, 24, 12, (253, 177, 103, 225))

    out = OUT_DIR / "deposit-map-beautify-preview.png"
    canvas.convert("RGB").resize((W, H), Image.Resampling.LANCZOS).save(out)
    print(out)


def pane_h_offset():
    return LAYOUT["plot_top"] + (594 - 280)


def draw_frosted_backing(canvas: Image.Image, x: float, y: float, w: float, h: float):
    ix, iy, iw, ih = round(x * S), round(y * S), round(w * S), round(h * S)
    region = canvas.crop((ix, iy, ix + iw, iy + ih)).filter(ImageFilter.GaussianBlur(8 * S))
    veil = Image.new("RGBA", region.size, (10, 32, 44, 150))
    region = Image.alpha_composite(region, veil)
    canvas.alpha_composite(region, (ix, iy))
    draw_sliced(canvas, "window-content-2", (x, y, w, h), (8, 24, 36, 110), mult=1.5)


def render_states():
    W, H = 2080, 920
    canvas = make_backdrop(W * S, H * S)
    draw_text(canvas, "矿簇详情 · 典型状态与自适应宽度", 56, 24, W - 112, 36, 24, (235, 246, 252, 245))
    draw_text(canvas, "游戏外静态预览（非 Unity／游戏内渲染） · 示例数据 · 下列三栏均为 1600 屏实际右栏尺寸 608 × 594",
              56, 62, W - 112, 24, 13, (185, 214, 232, 220))

    pw, ph = 608, 594
    gap = 48
    total_w = pw * 3 + gap * 2
    x0 = (W - total_w) / 2
    py = 162

    # State 1: mixed 3 states at 608 width (1600 screen)
    nodes1, miners1 = make_main_cluster()
    xs = [n[0] for n in nodes1] + [m[4] for m in miners1]
    ys = [n[1] for n in nodes1] + [m[5] for m in miners1]
    s1 = {
        "mode": "mixed", "nodes": nodes1, "miners": miners1, "icon": "iron-vein",
        "title": "铁矿脉 #01", "count_text": f"{len(nodes1)} 个矿点",
        "sub": f"切平面投影 · 上北下南 · 范围 {max(xs)-min(xs):.1f} × {max(ys)-min(ys):.1f} m",
        "rate_text": "已建理论产量  3.96K/min",
    }

    # State 2: all uncovered (matches real gameplay before placement: 7 orange nodes, 0 miners)
    nodes2 = [
        (-8.2, 4.5, 0), (-5.5, 6.8, 0), (-1.5, 7.4, 0), (2.2, 5.4, 0),
        (5.8, 2.0, 0), (-4.4, -2.6, 0), (1.0, -4.8, 0),
    ]
    s2 = {
        "mode": "uncovered", "nodes": nodes2, "miners": [], "icon": "iron-vein",
        "title": "铁矿脉 #03", "count_text": "7 个矿点",
        "sub": f"切平面投影 · 上北下南 · 范围 {max(n[0] for n in nodes2)-min(n[0] for n in nodes2):.1f} × {max(n[1] for n in nodes2)-min(n[1] for n in nodes2):.1f} m",
        "rate_text": "已建理论产量  0/min",
    }

    # State 3: empty selection
    s3 = {"mode": "empty", "empty_main": "没有匹配的矿簇"}

    titles = [
        ("三态混合 · 选中铁矿脉 #01", "绿 = 已建覆盖 · 蓝 = 仅待建覆盖 · 橙 = 无矿机覆盖"),
        ("全部无矿机覆盖 · 选中铁矿脉 #03", "数量为 0 的矿机槽保留置灰图标，比例条与产量如实归零"),
        ("空列表占位态 · 无匹配矿簇", "不显示误导性的全 0 统计，给出明确的下一步操作提示"),
    ]
    for i, (spec, (t, desc)) in enumerate(zip([s1, s2, s3], titles)):
        px = x0 + i * (pw + gap)
        # frosted glass backing like the host window body (no duplicate window border)
        draw_frosted_backing(canvas, px - 16, py - 12, pw + 32, ph + 24)
        draw_pane(canvas, px, py, pw, ph, spec)
        draw_text(canvas, t, px, py - 46, pw, 26, 16, (232, 245, 252, 245))
        draw_text(canvas, desc, px, py + ph + 24, pw + 20, 24, 12, (195, 222, 238, 225), bestfit=(11, 12), overflow=True)

    draw_text(canvas, "颜色与字号取自游戏内建 UI 资源与 AutoMiner 现有常量：绿 #8CE196 / 蓝 #7EC4FF / 橙 #FFB167 / 青 #61D8FF；字体 FZCDXJW 与 SAIRASB。",
              56, H - 40, W - 112, 24, 12, (170, 205, 226, 210))

    out = OUT_DIR / "deposit-map-beautify-states.png"
    canvas.convert("RGB").resize((W, H), Image.Resampling.LANCZOS).save(out)
    print(out)


if __name__ == "__main__":
    OUT_DIR.mkdir(parents=True, exist_ok=True)
    render_main()
    render_states()
