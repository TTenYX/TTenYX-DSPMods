"""Static, game-external preview for the AutoMiner deposit shape/coverage pane.

This script is a design preview only: it does not read a save, call Unity, or
prove in-game layout. Coordinates follow the intended 1680-wide window:
left table 870, gap 18, right pane 744, 20 rows -> 781 high.
"""
from functools import lru_cache
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont, ImageOps

ROOT = Path(__file__).resolve().parents[3]
OUT = Path(__file__).resolve().parents[1] / "docs" / "previews" / "deposit-map-ui-preview.png"
ICONS = ROOT / "12.分类图标库"
FONTS = Path("C:/Windows/Fonts")

S = 2
W, H = 1760, 1100
WIN_W, WIN_H = 1680, 781
WIN_X, WIN_Y = 40, 100

BG = "#0b141f"
PANEL = "#203343"
BAR = "#253e50"
DARK = "#111c27"
DARKER = "#0b1620"
INK = "#edf5f9"
HINT = "#aabdc9"
ACCENT = "#7bd9e7"
GREEN = "#8ce196"
BLUE = "#7ec4ff"
ORANGE = "#ffb167"
EDGE = "#456375"
ROW_SUMMARY = "#354e60"
ROW_DETAIL = "#162632"
ROW_SELECTED = "#2d4e63"

MINERALS = {
    "iron": ("铁矿脉", "铁矿__1001.png", "#83adde"),
    "copper": ("铜矿脉", "铜矿__1002.png", "#e98d63"),
    "coal": ("煤矿脉", "煤矿__1006.png", "#96a4af"),
    "stone": ("石矿脉", "石矿__1005.png", "#a9b3ba"),
    "titanium": ("钛矿脉", "钛石__1004.png", "#b8c2cc"),
    "silicon": ("硅矿脉", "硅石__1003.png", "#9eb7c8"),
}

ROWS = [
    # type, total, covered, bindings, large, rate, detail?
    ("iron", 67, 50, 56, 8, "15.84K", False),
    ("iron", 13, 9, 11, 2, "3.96K", True),
    ("iron", 16, 14, 15, 2, "3.96K", True),
    ("iron", 21, 15, 17, 2, "3.96K", True),
    ("iron", 17, 12, 13, 2, "3.96K", True),
    ("copper", 38, 27, 35, 6, "8.82K", False),
    ("copper", 11, 9, 10, 2, "2.94K", True),
    ("copper", 15, 10, 13, 2, "2.94K", True),
    ("copper", 12, 8, 12, 2, "2.94K", True),
    ("coal", 32, 24, 31, 4, "7.92K", False),
    ("coal", 16, 12, 15, 2, "3.96K", True),
    ("coal", 16, 12, 16, 2, "3.96K", True),
    ("stone", 26, 18, 24, 4, "7.92K", False),
    ("stone", 13, 9, 12, 2, "3.96K", True),
    ("stone", 13, 9, 12, 2, "3.96K", True),
    ("titanium", 44, 32, 41, 4, "7.92K", False),
    ("titanium", 22, 16, 20, 2, "3.96K", True),
    ("titanium", 22, 16, 21, 2, "3.96K", True),
    ("silicon", 24, 16, 22, 2, "3.96K", False),
    ("silicon", 24, 16, 22, 2, "3.96K", True),
]
SELECTED_ROW = 4

# Local tangent-plane sample (metres). x east, y north.
POINTS = [
    (-12, 8, "built"), (-8, 11, "built"), (-4, 9, "built"), (0, 12, "built"),
    (4, 9, "built"), (8, 11, "built"), (11, 6, "built"), (-13, 3, "built"),
    (-9, 5, "built"), (-5, 4, "built"), (-1, 6, "built"), (3, 2, "built"),
    (9, -5, "pending"), (12, -7, "pending"), (13, -10, "pending"),
    (-10, -6, "uncovered"), (-6, -8, "uncovered"),
]
MINERS = [
    (-8, 6, "large", "built"),
    (4, 5, "large", "built"),
    (10, -6, "large", "pending"),
    (14, -10, "small", "pending"),
]

image = Image.new("RGB", (W * S, H * S), BG)
d = ImageDraw.Draw(image)


@lru_cache(None)
def font(size, bold=False, symbol=False):
    name = "seguisym.ttf" if symbol else ("msyhbd.ttc" if bold else "msyh.ttc")
    return ImageFont.truetype(str(FONTS / name), int(round(size * S)))


def text(x, y, s, size=14, color=INK, anchor="lt", bold=False, symbol=False):
    d.text((round(x * S), round(y * S)), str(s), fill=color, font=font(size, bold, symbol), anchor=anchor)


def box(x, y, w, h, fill, outline=None, width=1, radius=0):
    if radius:
        d.rounded_rectangle((round(x * S), round(y * S), round((x + w) * S), round((y + h) * S)),
                            radius=round(radius * S), fill=fill, outline=outline, width=width * S)
    else:
        d.rectangle((round(x * S), round(y * S), round((x + w) * S) - 1, round((y + h) * S) - 1),
                    fill=fill, outline=outline, width=width * S)


def line(x1, y1, x2, y2, color, width=1):
    d.line((round(x1 * S), round(y1 * S), round(x2 * S), round(y2 * S)), fill=color, width=max(1, round(width * S)))


def circle(cx, cy, r, fill, outline=None, width=1):
    d.ellipse((round((cx - r) * S), round((cy - r) * S), round((cx + r) * S), round((cy + r) * S)),
              fill=fill, outline=outline, width=max(1, round(width * S)))


@lru_cache(None)
def icon(name, size, tint=None):
    path = ICONS / ("物品" if "__100" in name else "建筑") / name
    im = Image.open(path).convert("RGBA")
    im.thumbnail((size * S, size * S), Image.Resampling.LANCZOS)
    if tint:
        alpha = im.getchannel("A")
        gray = ImageOps.grayscale(im)
        colored = ImageOps.colorize(gray, black="#1c4a6e", white=tint)
        im = colored.convert("RGBA")
        im.putalpha(alpha)
    canvas = Image.new("RGBA", (size * S, size * S), (0, 0, 0, 0))
    canvas.alpha_composite(im, ((size * S - im.width) // 2, (size * S - im.height) // 2))
    return canvas


def paste_icon(name, cx, cy, size, tint=None, alpha=1.0):
    im = icon(name, size, tint)
    if alpha < 1.0:
        a = im.getchannel("A").point(lambda v: int(v * alpha))
        im = im.copy()
        im.putalpha(a)
    image.paste(im, (round((cx - size / 2) * S), round((cy - size / 2) * S)), im)


def button(x, y, w, h, title, fill=BAR, outline=EDGE, color=INK, size=13, selected=False):
    box(x, y, w, h, fill, outline, 1)
    if selected:
        box(x, y, 3, h, ACCENT)
    text(x + w / 2, y + h / 2 - 0.5, title, size, color, anchor="mm")


def draw_shell():
    # shadow
    box(WIN_X + 4, WIN_Y + 6, WIN_W, WIN_H, "#050a10", radius=8)
    box(WIN_X, WIN_Y, WIN_W, WIN_H, PANEL, EDGE, 1, radius=8)
    # header strip
    d.rounded_rectangle((WIN_X * S, WIN_Y * S, (WIN_X + WIN_W) * S, (WIN_Y + 56) * S),
                        radius=8 * S, fill=BAR)
    d.rectangle((WIN_X * S, (WIN_Y + 44) * S, (WIN_X + WIN_W) * S, (WIN_Y + 56) * S), fill=BAR)
    box(WIN_X, WIN_Y, 3, 56, ACCENT)
    text(WIN_X + 34, WIN_Y + 17, "行星批量采矿", 19, INK, bold=True)
    # gear + pin, matching the main panel header order
    text(WIN_X + 162, WIN_Y + 16, "⚙", 20, INK, symbol=True)
    text(WIN_X + 194, WIN_Y + 17, "◇", 18, HINT, symbol=True)
    text(WIN_X + WIN_W - 34, WIN_Y + 15, "×", 22, ACCENT, anchor="mt", symbol=True)

    # planet name
    text(WIN_X + 24, WIN_Y + 66, "Giausar III", 16, INK)

    # equipment toolbar
    bx, by, bw, bh = WIN_X + 24, WIN_Y + 84, WIN_W - 48, 36
    box(bx, by, bw, bh, DARK)
    for i, (name, label) in enumerate((("大型采矿机__2316.png", "大"), ("原油萃取站__2307.png", "油"), ("轨道采集器__2305.png", "轨"))):
        x = bx + 5 + i * 34
        box(x, by + 4, 28, 28, "#aa6e40" if i == 0 else "#223344", "#6e7f8f" if i == 0 else EDGE)
        if (ICONS / "建筑" / name).exists():
            paste_icon(name, x + 14, by + 18, 26, alpha=1.0 if i == 0 else 0.45)
        else:
            text(x + 14, by + 18, label, 12, INK if i == 0 else HINT, anchor="mm")
    button(bx + 115, by + 4, 92, 28, "批量铺设", "#35424d")
    button(bx + 221, by + 4, 28, 28, "小", "#2a3b4c", color=HINT)
    button(bx + 253, by + 4, 152, 28, "密铺当前采矿机", "#35424d", color=HINT)
    button(bx + 413, by + 4, 92, 28, "补齐电网", "#35424d", color=HINT)
    button(bx + bw - 178, by + 4, 176, 28, "自动前往待建造矿机：关", "#35424d", color=INK, size=12)

    # mineral filter row
    fx, fy = WIN_X + 24, WIN_Y + 126
    box(fx, fy, WIN_W - 48, 54, "#0f1b27")
    button(fx, fy + 4, 45, 28, "ALL", "#35424d")
    selected = {"iron", "copper", "coal"}
    for i, key in enumerate(MINERALS):
        x = fx + 55 + i * 34
        box(x, fy + 4, 28, 28, "#a5673c" if key in selected else "#192c3b")
        paste_icon(MINERALS[key][1], x + 14, fy + 18, 25, alpha=1.0 if key in selected else 0.36)
    text(fx, fy + 39, "矿物种类已选择　3/6", 13, HINT)
    text(fx + (WIN_W - 48), fy + 39, "已建覆盖 167/231　·　未覆盖 64 点，涉及 14 簇", 13, ACCENT, anchor="rt")

    # table header + rows
    tx, ty = WIN_X + 24, WIN_Y + 187
    tw, th = 870, 506
    box(tx, ty, tw, th, DARK)
    hh = 26
    box(tx, ty, tw, hh, "#0c1b27")
    text(tx + 8, ty + 13, "矿簇", 13, HINT, anchor="lm")
    button(tx + 60, ty + 3, 80, 20, "全部折叠", "#2a3d4d", color=HINT, size=11)
    for label, end in (("矿脉数量", 264), ("已覆盖矿脉数", 364), ("未覆盖", 444), ("等效开采矿脉数", 556)):
        selected_sort = end == 444
        text(tx + end, ty + 13, label, 12, ACCENT if selected_sort else HINT, anchor="rm")
        if selected_sort:
            box(tx + end + 4, ty + 4, 16, 18, "#426979")
            text(tx + end + 12, ty + 13, "▼", 11, INK, anchor="mm")
        else:
            text(tx + end + 12, ty + 13, "↕", 12, HINT, anchor="mm")
    for label, end in (("复用矿脉数", 644), ("矿机数量", 678), ("理论产量 /min", 804)):
        text(tx + end, ty + 13, label, 12, HINT, anchor="rm" if end != 678 else "mm")

    row_y = ty + hh
    detail_ordinal = {}
    for i, (key, total, covered, bindings, large, rate, detail) in enumerate(ROWS):
        name, icon_name, _ = MINERALS[key]
        y = row_y + i * 24
        selected_row = i == SELECTED_ROW
        if selected_row:
            box(tx, y, tw, 24, ROW_SELECTED)
            box(tx, y, 3, 24, ACCENT)
        elif not detail:
            box(tx, y, tw, 24, ROW_SUMMARY)
        else:
            box(tx, y, tw, 24, ROW_DETAIL)
        if detail:
            detail_ordinal[key] = detail_ordinal.get(key, 0) + 1
            ordinal = detail_ordinal[key]
            text(tx + 6, y + 12, f"#{ordinal:02}", 12, HINT, anchor="lm")
            paste_icon(icon_name, tx + 54, y + 12, 18)
            text(tx + 68, y + 12, name, 14, INK, anchor="lm")
            text(tx + 837, y + 12, "↗", 16, INK, anchor="mm")
        else:
            count = sum(1 for r in ROWS if r[0] == key and r[6])
            button(tx + 3, y + 2, 18, 20, "▼", "#466377", color=INK, size=10)
            paste_icon(icon_name, tx + 34, y + 12, 18)
            text(tx + 48, y + 12, f"{name}（{count} 簇）", 14, INK, anchor="lm")
        reused = bindings - covered
        values = [
            (264, total, GREEN if covered == total else INK),
            (364, covered, GREEN if covered == total else INK),
            (444, total - covered, ORANGE if total > covered else HINT),
            (556, bindings, ORANGE if bindings > covered else INK),
            (644, reused, BLUE if reused > 0 else INK),
        ]
        for end, value, color in values:
            text(tx + end, y + 12, value, 14, color, anchor="rm")
        if large:
            button(tx + 664, y + 2, 18, 18, "大", "#345d86", color=INK, size=10)
            text(tx + 702, y + 17, large, 10, INK, anchor="rm", bold=True)
        text(tx + 804, y + 12, rate, 13, INK, anchor="rm")

    # footer under the left table only; the right pane keeps its full height
    fy = ty + th + 8
    text(tx, fy + 8, "双机寻优 · 可能重排孤立单台，须确认", 13, HINT)
    text(tx, fy + 31, "正在铺设固体矿 4/9 · 已排 2 · 已有 1 · 受阻 1 · 缺料 0 · 成对 2", 13, INK)
    button(tx + tw - 110, fy + 26, 110, 24, "停止批量", "#426475")
    box(tx, fy + 66, tw - 120, 3, "#12212e")
    box(tx, fy + 66, int((tw - 120) * 4 / 9), 3, ACCENT)


def draw_right_pane():
    px, py = WIN_X + 24 + 870 + 18, WIN_Y + 187
    pw, ph = 744, 594
    box(px, py, pw, ph, DARK, EDGE, 1)

    # header
    paste_icon(MINERALS["iron"][1], px + 16 + 12, py + 14 + 12, 24)
    text(px + 46, py + 14 + 2, "铁矿脉 #04", 17, INK, bold=True)
    text(px + pw - 16, py + 14 + 6, "17 个矿点", 13, HINT, anchor="rt")

    # map
    mx, my, mw, mh = px + 16, py + 52, pw - 32, 330
    box(mx, my, mw, mh, DARKER, "#3f596d", 1)
    # bounds and scale
    pad = 36
    xs = [p[0] for p in POINTS]
    ys = [p[1] for p in POINTS]
    minx, maxx, miny, maxy = min(xs), max(xs), min(ys), max(ys)
    scale = min((mw - 2 * pad) / (maxx - minx), (mh - 2 * pad) / (maxy - miny))
    cx0 = (minx + maxx) / 2
    cy0 = (miny + maxy) / 2
    mcx, mcy = mx + mw / 2, my + mh / 2

    def proj(x, y):
        return mcx + (x - cx0) * scale, mcy - (y - cy0) * scale

    # metric grid: 5 m, low contrast
    grid = 5
    gx = -30
    while gx <= 30:
        x, _ = proj(gx, cy0)
        if mx + 1 < x < mx + mw - 1:
            line(x, my + 1, x, my + mh - 1, "#1a2b39", 1)
        gx += grid
    gy = -30
    while gy <= 30:
        _, y = proj(cx0, gy)
        if my + 1 < y < my + mh - 1:
            line(mx + 1, y, mx + mw - 1, y, "#1a2b39", 1)
        gy += grid

    # veins: draw uncovered first, then pending, then built
    order = {"uncovered": 0, "pending": 1, "built": 2}
    for x, y, state in sorted(POINTS, key=lambda p: order[p[2]]):
        sx, sy = proj(x, y)
        color = {"built": GREEN, "pending": BLUE, "uncovered": ORANGE}[state]
        circle(sx, sy, 5.8, "#07121b")
        circle(sx, sy, 5.2, color, "#07121b", 1.2)
        circle(sx - 1.5, sy - 1.6, 1.5, "#ffffff")

    # miners: built full colour, pending blue tint, with ring
    for x, y, kind, state in MINERS:
        sx, sy = proj(x, y)
        size = 34 if kind == "large" else 26
        ring = GREEN if state == "built" else BLUE
        circle(sx, sy, size / 2 + 3, "#07121b")
        circle(sx, sy, size / 2 + 2, "#182b3a", ring, 1.4)
        name = "大型采矿机__2316.png" if kind == "large" else "采矿机__2301.png"
        paste_icon(name, sx, sy, size - 2, tint=BLUE if state == "pending" else None)

    # north arrow
    nx, ny = mx + mw - 30, my + 28
    text(nx, ny - 22, "N", 12, INK, anchor="mm", bold=True)
    line(nx, ny + 12, nx, ny - 12, INK, 1.4)
    line(nx, ny - 12, nx - 5, ny - 4, INK, 1.4)
    line(nx, ny - 12, nx + 5, ny - 4, INK, 1.4)

    # scale bar: 5 m
    sx0, sy0 = mx + 18, my + mh - 20
    bar = 5 * scale
    line(sx0, sy0, sx0 + bar, sy0, INK, 1.6)
    line(sx0, sy0 - 4, sx0, sy0 + 4, INK, 1.6)
    line(sx0 + bar, sy0 - 4, sx0 + bar, sy0 + 4, INK, 1.6)
    text(sx0 + bar / 2, sy0 - 8, "5 m", 12, HINT, anchor="mb")

    # legend
    ly = my + mh + 12
    lx = px + 16
    for label, color in (("已建覆盖", GREEN), ("仅待建覆盖", BLUE), ("无矿机覆盖", ORANGE)):
        circle(lx + 5, ly + 8, 4.5, color)
        text(lx + 15, ly + 1, label, 13, INK)
        lx += 112
    text(px + pw - 16, ly + 1, "悬停查看明细", 12, HINT, anchor="rt")

    # divider
    line(px + 16, ly + 30, px + pw - 16, ly + 30, "#355066", 1)

    # three-state counters
    sy = ly + 42
    stats = [(GREEN, "12", "已建覆盖"), (BLUE, "3", "仅待建覆盖"), (ORANGE, "2", "无矿机覆盖")]
    for i, (color, value, label) in enumerate(stats):
        sx = px + 16 + i * 150
        text(sx, sy, value, 28, color, bold=True)
        text(sx + 42, sy + 12, label, 13, INK)
    text(px + 16, sy + 40, "左表「未覆盖 5」= 仅待建 3 + 无矿机 2", 12, HINT)

    # miner rows
    my1 = sy + 62
    text(px + 16, my1, "已建矿机", 13, HINT)
    paste_icon("大型采矿机__2316.png", px + 92, my1 + 9, 22)
    text(px + 107, my1 + 1, "×2", 13, INK)
    paste_icon("采矿机__2301.png", px + 146, my1 + 9, 20)
    text(px + 159, my1 + 1, "×0", 13, HINT)
    text(px + pw - 16, my1 + 1, "已建理论产量  3.96K/min", 13, INK, anchor="rt")

    my2 = my1 + 26
    text(px + 16, my2, "待建矿机", 13, HINT)
    paste_icon("大型采矿机__2316.png", px + 92, my2 + 9, 22, tint=BLUE)
    text(px + 107, my2 + 1, "×1", 13, INK)
    paste_icon("采矿机__2301.png", px + 146, my2 + 9, 20, tint=BLUE)
    text(px + 159, my2 + 1, "×1", 13, INK)
    text(px + pw - 16, my2 + 1, "不计入左表覆盖与产量", 12, HINT, anchor="rt")

    text(px + 16, py + ph - 24, "单击左侧矿簇切换 · 图中矿机为实际位置", 12, HINT)


def draw_tooltips():
    y = WIN_Y + WIN_H + 46
    text(40, y, "悬停示例", 16, INK, bold=True)
    text(40, y + 24, "提示框为原生样式示意；正式实现使用游戏内悬浮提示。", 13, HINT)
    ty = y + 56
    # point tooltip
    box(40, ty, 360, 78, "#182632", "#6e8ca3", 1)
    text(60, ty + 12, "仅待建覆盖", 15, ORANGE, bold=True)
    text(60, ty + 40, "铁矿脉 #04 · 只被待建矿机引用", 13, "#d7e3ec")
    # miner tooltip
    box(430, ty, 430, 78, "#182632", "#6e8ca3", 1)
    text(450, ty + 12, "大型采矿机 · 待建（未供料）", 15, ORANGE, bold=True)
    text(450, ty + 40, "绑定 2 个矿点 · 铁矿脉 #04 · 等待建设无人机补料", 13, "#d7e3ec")
    # width rule
    text(900, ty + 4, "宽度规则", 14, INK, bold=True)
    text(900, ty + 28, "设计宽 1680 = 左表 870 + 间距 18 + 右栏 744", 13, HINT)
    text(900, ty + 48, "1600 屏可用 1544 → 右栏收窄到 608；过窄隐藏右栏并回退 918 单栏", 13, HINT)


def main():
    draw_shell()
    draw_right_pane()
    text(40, 30, "AutoMiner · 矿簇形状与覆盖详情", 26, INK, bold=True)
    text(40, 68, "游戏外静态预览 · 非 Unity／游戏内渲染 · 示例数据，图标取自本地图标库 · 1680 × 781（20 行）", 14, HINT)
    draw_tooltips()
    text(40, H - 30, "本图只用于确认布局、信息层级与配色；实现后仍需 Unity 实机验收。", 13, ORANGE)
    OUT.parent.mkdir(parents=True, exist_ok=True)
    image.resize((W, H), Image.Resampling.LANCZOS).save(OUT)
    print(OUT)


if __name__ == "__main__":
    main()
