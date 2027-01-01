# -*- coding: utf-8 -*-
"""Static (non-Unity) preview for the blueprint drag-ghost redesign.

Left: current behaviour  -> source card hidden, only a 240x34 text strip follows the mouse.
Right: proposed behaviour -> a 0.8x clone of the real file card follows the mouse,
       plus a "移动到：<folder>" hint and a highlighted target folder (like BlueprintTweaks).

Run: python -X utf8 -B BlueprintPlus/tools/make_drag_preview.py
"""
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

ROOT = Path(__file__).resolve().parents[3]
OUT = ROOT / "0.MOD设计目标" / "BlueprintPlus" / "preview" / "BlueprintPlus-蓝图拖拽预览.png"

W, H = 1920, 1080
BG0, BG1 = (12, 25, 31), (18, 42, 52)
PANEL = (31, 54, 64)
PANEL_EDGE = (62, 99, 111)
CARD = (40, 66, 78)
CARD_EDGE = (86, 124, 136)
TEXT = (231, 237, 237)
MUTED = (154, 176, 183)
CYAN = (105, 215, 229)
GOLD = (232, 176, 106)
GREEN = (139, 214, 167)
RED = (227, 154, 125)

F_REG = "C:/Windows/Fonts/msyh.ttc"
F_BOLD = "C:/Windows/Fonts/msyhbd.ttc"


def font(size, bold=False):
    return ImageFont.truetype(F_BOLD if bold else F_REG, size)


def rr(d, box, r, fill=None, outline=None, width=1):
    d.rounded_rectangle(box, radius=r, fill=fill, outline=outline, width=width)


def text(d, xy, s, f, fill=TEXT, anchor="la"):
    d.text(xy, s, font=f, fill=fill, anchor=anchor)


def draw_gradient():
    im = Image.new("RGB", (W, H), BG0)
    px = im.load()
    for y in range(H):
        for x in range(0, W, 8):
            t = (x / W * 0.6 + y / H * 0.4)
            c = tuple(int(BG0[i] + (BG1[i] - BG0[i]) * t) for i in range(3))
            for k in range(8):
                if x + k < W:
                    px[x + k, y] = c
    return im


def folder_icon(d, x, y, s, col=GOLD):
    """Simple folder glyph."""
    d.rounded_rectangle((x, y + s * 0.18, x + s, y + s), radius=4, fill=col)
    d.rounded_rectangle((x, y, x + s * 0.45, y + s * 0.3), radius=3, fill=col)


def file_icon(d, x, y, s, col=CYAN):
    d.rounded_rectangle((x, y, x + s, y + s), radius=4, outline=col, width=2, fill=(24, 46, 56))
    for i, yy in enumerate((0.28, 0.45, 0.62)):
        d.line((x + s * 0.18, y + s * yy, x + s * (0.82 - i * 0.12), y + s * yy), fill=col, width=2)


def card(base, x, y, w, h, name, is_dir=False, dim=False, highlight=False, scale=1.0):
    """A blueprint file card centred on (x, y) at the given scale."""
    cw, ch = int(100 * scale), int(110 * scale)
    x0, y0 = int(x - cw / 2), int(y - ch / 2)
    d = ImageDraw.Draw(base)
    edge = GREEN if highlight else CARD_EDGE
    fill = CARD if not dim else (30, 48, 57)
    rr(d, (x0, y0, x0 + cw, y0 + ch), int(6 * scale), fill=fill, outline=edge, width=3 if highlight else 1)
    ic = cw * 0.44
    ix, iy = x0 + (cw - ic) / 2, y0 + ch * 0.13
    if is_dir:
        folder_icon(d, ix, iy, ic)
    else:
        file_icon(d, ix, iy, ic, MUTED if dim else CYAN)
    fs = max(10, int(13 * scale))
    text(d, (x0 + cw / 2, y0 + ch * 0.72), name, font(fs), TEXT if not dim else MUTED, anchor="ma")


def cursor(d, x, y):
    pts = [(x, y), (x + 4, y + 30), (x + 12, y + 21), (x + 22, y + 22)]
    d.polygon(pts, fill=(245, 248, 250), outline=(30, 40, 46))


def panel(base, x, y, w, h, title, tone):
    d = ImageDraw.Draw(base)
    rr(d, (x, y, x + w, y + h), 18, fill=PANEL, outline=PANEL_EDGE, width=2)
    rr(d, (x + 26, y + 22, x + 26 + 178, y + 62), 10, fill=tone)
    text(d, (x + 115, y + 42), title, font(24, True), (15, 30, 36), anchor="mm")


def grid(base, x, y):
    """8 cards (4 x 2) inside a panel; returns centre points."""
    names = ["化工", "物流", "化工厂参数", "精炼厂", "蓝图·炼油", "蓝图·分馏", "蓝图·重氢", "蓝图·光子"]
    pts = {}
    for i, n in enumerate(names):
        cx = x + 98 + (i % 4) * 150
        cy = y + 105 + (i // 4) * 150
        pts[n] = (cx, cy)
    return pts


def draw_grid(base, x, y, hide=()):
    pts = grid(base, x, y)
    names = ["化工", "物流", "化工厂参数", "精炼厂", "蓝图·炼油", "蓝图·分馏", "蓝图·重氢", "蓝图·光子"]
    for i, n in enumerate(names):
        if n in hide:
            continue
        cx, cy = pts[n]
        card(base, cx, cy, 0, 0, n, is_dir=(i < 2), highlight=(n == "化工" and "化工" in hide))
    return pts


def main():
    im = draw_gradient()
    d = ImageDraw.Draw(im)
    text(d, (60, 36), "BlueprintPlus · 蓝图文件拖拽效果预览", font(40, True), TEXT)
    text(d, (60, 88), "左：当前（文字条）   右：改成与 BPT 同类的「文件卡片跟随鼠标」   示意图，非 Unity / 游戏内渲染",
         font(22), MUTED)

    # -------- left: current --------
    px, py, pw, ph = 40, 140, 900, 860
    panel(im, px, py, pw, ph, "现在", RED)
    text(d, (px + 230, py + 42), "隐藏源文件 + 240×34 深色文字条", font(24), MUTED)
    # breadcrumb strip
    rr(d, (px + 30, py + 88, px + pw - 30, py + 128), 8, fill=(22, 40, 48), outline=PANEL_EDGE)
    text(d, (px + 46, py + 108), "蓝图  /  化工", font(20), MUTED, anchor="lm")
    draw_grid(im, px + 20, py + 150, hide=("化工厂参数",))
    # cursor + thin text strip
    cx, cy = px + 500, py + 560
    cursor(d, cx, cy)
    sx, sy = cx + 18, cy + 44
    rr(d, (sx, sy, sx + 300, sy + 44), 6, fill=(31, 61, 74), outline=(120, 160, 172))
    text(d, (sx + 12, sy + 22), "化工厂参数  →  化工", font(20), TEXT, anchor="lm")
    # notes
    notes = [
        "① 拖起来后源卡片被 SetActive(false)，格子上直接空了一格",
        "② 跟着鼠标的只有一个 240×34 文字条，看不到文件图标 / 名称卡片",
        "③ 目标只靠文字条里的小字“→ 化工”，没有高亮与“移动到”提示",
    ]
    for i, n in enumerate(notes):
        text(d, (px + 40, py + 640 + i * 40), n, font(22), RED)
    text(d, (px + 40, py + 790), "观感：和 BPT 那种“把文件拿在手上”的拖拽差距明显", font(22, True), RED)

    # -------- right: proposed --------
    px2 = 980
    panel(im, px2, py, pw, ph, "改后", GREEN)
    text(d, (px2 + 230, py + 42), "克隆文件卡片 0.8× 跟随 + “移动到”提示 + 目标高亮", font(24), MUTED)
    rr(d, (px2 + 30, py + 88, px2 + pw - 30, py + 128), 8, fill=(22, 40, 48), outline=PANEL_EDGE)
    text(d, (px2 + 46, py + 108), "蓝图  /  化工", font(20), MUTED, anchor="lm")
    draw_grid(im, px2 + 20, py + 150, hide=("化工厂参数",))
    # target "化工" highlighted (redraw border)
    pts = grid(im, px2 + 20, py + 150)
    tx, ty = pts["化工"]
    card(im, tx, ty, 0, 0, "化工", is_dir=True, highlight=True)
    # ghost = 0.8x card at the mouse
    gx, gy = px2 + 500, py + 420
    cursor(d, gx, gy)
    card(im, gx + 44, gy + 40, 0, 0, "化工厂参数", scale=0.8)
    # move hint pill (BPT style "移动到 <path>")
    hx, hy = gx - 150, gy + 104
    rr(d, (hx, hy, hx + 290, hy + 44), 22, fill=(24, 62, 52), outline=GREEN, width=2)
    text(d, (hx + 20, hy + 22), "移动到   /化工", font(21, True), GREEN, anchor="lm")
    # notes
    notes2 = [
        "① 拖动时用 browser.fileItemPrefab 克隆真卡片（图标 + 名称），缩 0.8×，居中跟手",
        "② 源格子照旧隐藏，但手上那张卡片就是当前文件 —— 一眼知道在拖什么",
        "③ 悬停在文件夹 / 面包屑上：目标加绿框，另出提示“移动到   /化工”",
        "④ 落点无效时不显示提示；松手逻辑、重名报错、刷新保持现状",
    ]
    for i, n in enumerate(notes2):
        text(d, (px2 + 40, py + 640 + i * 40), n, font(22), GREEN)
    text(d, (px2 + 40, py + 820), "视觉与 BPT 的 UIDragBlueprint 一致（它也是 0.8× 克隆卡片 + “移动到”文案）",
         font(22, True), GREEN)

    text(d, (60, H - 40), "Static mock drawn with PIL · not an in-game screenshot · 2026-12-19", font(18), MUTED)

    OUT.parent.mkdir(parents=True, exist_ok=True)
    im.save(OUT)
    print("wrote", OUT, im.size)


if __name__ == "__main__":
    main()
