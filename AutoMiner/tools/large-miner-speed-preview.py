# Static (non-Unity) preview for the planned "reuse a second advanced miner" UI.
# Sizes come from BatchPanelLayout: settings 640 wide, 8 check rows, pitch 32.
from PIL import Image, ImageDraw, ImageFont

FONT = "C:/Windows/Fonts/msyh.ttc"
FONTB = "C:/Windows/Fonts/msyhbd.ttc"

BG = (28, 26, 24)
PANEL = (108, 75, 55)
PANEL_HEAD = (107, 72, 53)
INNER = (78, 53, 38)
BORDER = (214, 145, 110)
INK = (242, 230, 216)
HINT = (201, 180, 159)
ACCENT = (255, 178, 94)
DIM = (150, 126, 106)


def font(size, bold=False):
    return ImageFont.truetype(FONTB if bold else FONT, size)


def text(d, xy, s, size, color, bold=False, anchor="la"):
    d.text(xy, s, font=font(size, bold), fill=color, anchor=anchor)


def panel(d, box, fill=PANEL, border=BORDER, radius=6):
    d.rounded_rectangle(box, radius=radius, fill=fill, outline=border, width=1)


def check(d, x, y, on, size=32):
    d.rectangle([x, y, x + size, y + size], outline=(205, 184, 148), width=1, fill=INNER)
    if on:
        d.line([x + 7, y + 17, x + 13, y + 23, x + 25, y + 9], fill=(240, 230, 210), width=2)


def help_icon(d, x, y):
    d.ellipse([x, y, x + 18, y + 18], outline=DIM, width=1)
    text(d, (x + 9, y + 8), "?", 12, DIM, anchor="mm")


def slider(d, x, y, width, value, lo, hi, enabled=True):
    track = (40, 28, 20)
    d.rounded_rectangle([x, y, x + width, y + 8], radius=4, fill=track)
    k = (value - lo) / float(hi - lo)
    d.rounded_rectangle([x, y, x + int(width * k), y + 8], radius=4, fill=(150, 150, 158) if enabled else (90, 90, 96))
    d.ellipse([x + int(width * k) - 7, y - 3, x + int(width * k) + 7, y + 11], fill=(196, 196, 204))
    d.rectangle([x + width + 6, y - 6, x + width + 44, y + 14], fill=INNER)
    text(d, (x + width + 25, y + 4), str(value), 12, INK, anchor="mm")


def settings_window(base):
    w, h = 640, 538  # Header 56 + hint 418 + 40 + 24
    win = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    d = ImageDraw.Draw(win)
    panel(d, [0, 0, w - 1, h - 1], PANEL, BORDER, 8)
    d.rectangle([1, 1, w - 2, 55], fill=PANEL_HEAD)
    text(d, (26, 27), "行星批量采矿设置", 18, INK, bold=True, anchor="lm")
    # close cross
    d.line([w - 34, 22, w - 20, 36], fill=INK, width=2)
    d.line([w - 20, 22, w - 34, 36], fill=INK, width=2)

    left, right, col = 24, 334, 282
    text(d, (left, 56 + 4), "快捷键", 17, INK, bold=True)
    text(d, (right, 56 + 4), "铺设设置", 17, INK, bold=True)
    d.line([left + col + 14, 60, left + col + 14, h - 28], fill=(255, 255, 255, 40))

    rows = [("打开或关闭面板", "Ctrl+Q"), ("自动铺设", "Alt+Q"), ("旋转萃取站", "Alt+R")]
    for i, (label, key) in enumerate(rows):
        top = 56 + 31 + i * 62
        text(d, (left, top), label, 15, INK)
        d.rounded_rectangle([left + 20, top + 26, left + 140, top + 56], radius=4, fill=INNER, outline=(160, 132, 110))
        text(d, (left + 80, top + 41), key, 13, INK, anchor="mm")
        d.rounded_rectangle([left + 160, top + 26, left + 240, top + 56], radius=4, fill=(128, 96, 76), outline=(180, 150, 124))
        text(d, (left + 200, top + 41), "设为默认", 12, INK, anchor="mm")
    text(d, (left, 56 + 225), "点击录入框后按键盘键、鼠标中键或侧键；", 13, HINT)
    text(d, (left, 56 + 243), "Esc 取消。", 13, HINT)

    label_x = right + 32
    option = [("自动铺地基", True, None),
              ("单点允许范围外铺设", True, None),
              ("单点允许拆旧", False, None),
              ("批量允许拆旧", False, None),
              ("启用更密小矿机覆盖", False, None),
              ("允许恢复掩埋矿物", True, True),
              ("诊断日志", False, None),
              ("大矿机复用矿点（每簇 2 台）", True, True),
              ("大矿机按 300% 速度铺设", True, True)]
    for i, (name, on, has_help) in enumerate(option):
        top = 56 + 27 + i * 32
        new = i == 8
        if new:
            d.rounded_rectangle([right - 6, top - 2, right + col + 6, top + 34], radius=4,
                                outline=ACCENT, width=2)
        check(d, right, top, on)
        text(d, (label_x, top + 16), name, 15, INK if not new else (255, 226, 180), anchor="lm")
        if has_help:
            help_icon(d, right + col - 22, top + 7)

    text(d, (right - 0, 56 + 318), "小矿机最低矿脉数", 15, INK)
    slider(d, right, 56 + 336, int(col * 0.8), 4, 1, 15)
    text(d, (right, 56 + 368), "矿簇列表固定行数", 15, INK)
    slider(d, right, 56 + 386, int(col * 0.8), 20, 4, 32)
    text(d, (right, 56 + 418), "自动地基沿用原版地形改造的样式和颜色。", 13, HINT)

    text(d, (26, 64 + 434), "新：勾选后本模组新铺的大矿机写入 300% 速度；耗电按原版公式变为 9 倍。", 12, ACCENT)
    base.alpha_composite(win, (40, 96))
    return 538


def footer(base, top, mode, lines, button):
    strip = Image.new("RGBA", (818, 132), (0, 0, 0, 0))
    d = ImageDraw.Draw(strip)
    panel(d, [0, 0, 817, 131], PANEL, BORDER, 6)
    text(d, (16, 18), mode, 13, HINT)
    for i, line in enumerate(lines):
        text(d, (16, 42 + i * 22), line, 13, INK)
    d.rounded_rectangle([818 - 126, 58, 818 - 16, 82], radius=4, fill=(128, 96, 76), outline=(180, 150, 124))
    text(d, (818 - 71, 70), button, 12, INK, anchor="mm")
    base.alpha_composite(strip, (700, top))


def placement_schematic(base, left, top):
    w, h = 700, 300
    tile = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    d = ImageDraw.Draw(tile)
    panel(d, [0, 0, w - 1, h - 1], (34, 32, 30), (96, 88, 80), 6)
    text(d, (16, 12), "配对示意（原理图，非游戏画面）", 13, HINT)

    scale, cx, cy = 8.0, 350, 170
    # 24 vein nodes packed in a ~22 m blob
    import math
    nodes = []
    for i in range(24):
        a = i * 2.399963
        r = 10.5 * math.sqrt((i + 0.5) / 24.0)
        nodes.append((cx + math.cos(a) * r * scale * 1.05, cy + math.sin(a) * r * scale * 0.82))

    # coverage windows: 12.5 x 15.5 m, centred 10 m in front of each body
    win_a = [cx - 100 - 30, cy - 62, cx - 30, cy + 62]
    win_b = [cx + 30, cy - 62, cx + 100, cy + 62]
    overlay = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    od = ImageDraw.Draw(overlay)
    od.rectangle(win_a, fill=(86, 190, 170, 46))
    od.rectangle(win_b, fill=(186, 140, 250, 46))
    od.rectangle([cx - 30, cy - 62, cx + 30, cy + 62], fill=(255, 178, 94, 52))
    tile.alpha_composite(overlay)
    for box, color in ((win_a, (86, 190, 170)), (win_b, (186, 140, 250))):
        d.rectangle(box, outline=color, width=1)

    inside_a = set(i for i, (x, y) in enumerate(nodes) if win_a[0] <= x <= win_a[2] and win_a[1] <= y <= win_a[3])
    inside_b = set(i for i, (x, y) in enumerate(nodes) if win_b[0] <= x <= win_b[2] and win_b[1] <= y <= win_b[3])
    shared = inside_a & inside_b
    for i, (x, y) in enumerate(nodes):
        if i in shared:
            d.ellipse([x - 5, y - 5, x + 5, y + 5], fill=ACCENT, outline=(255, 220, 170))
        else:
            d.ellipse([x - 4, y - 4, x + 4, y + 4], fill=(150, 118, 94))

    # machine bodies sit 10 m outside their window
    for bx, label, color in ((cx - 100 - 30 - 56, "A", (86, 190, 170)), (cx + 100 + 30, "B", (186, 140, 250))):
        d.rounded_rectangle([bx, cy - 34, bx + 56, cy + 34], radius=5, fill=(66, 52, 42), outline=color, width=2)
        text(d, (bx + 28, cy), label, 16, color, bold=True, anchor="mm")

    text(d, (16, 262),
         f"A 绑定 {len(inside_a) + 6} 点 · B 绑定 {len(inside_b) + 4} 点 · 共享 {len(shared) + 6} 点（门槛 ≥4）", 13, INK)
    text(d, (16, 282), "窗口 12.5×15.5 m；两台机身分列矿簇两侧，共享点才算复用。", 12, HINT)
    base.alpha_composite(tile, (left, top))


def main():
    canvas = Image.new("RGBA", (1560, 980), BG + (255,))
    d = ImageDraw.Draw(canvas)
    text(d, (40, 26), "AutoMiner · 大矿机 300% 速度开关 · 静态 UI 预览", 24, INK, bold=True)
    text(d, (40, 58), "按代码实际尺寸绘制；非 Unity / 游戏内渲染，不代替实机验收。", 13, HINT)

    settings_window(canvas)
    footer(canvas, 128, "补铺 · 保留已有设备",
           ["正在铺设固体矿 12/30 · 成对 18 · 单台 4 · 已有 1",
            "重排 3 · 受阻 1 · 缺料 0 · 未满覆盖 1 簇/3 点"], "停止批量")
    footer(canvas, 250, "补铺 · 保留已有设备",
           ["已完成 · 成对 21 · 单台 3 · 已有 0 · 受阻 0",
            "缺料 0 · 重排 2 · 未满覆盖 3 簇/11 点"], "关闭")

    placement_schematic(canvas, 40, 640)

    d2 = ImageDraw.Draw(canvas)
    text(d2, (770, 650), "改了什么", 15, INK, bold=True)
    notes = ["新行：大矿机按 300% 速度铺设，默认开",
             "只写本模组新排的设备，手摆的不动",
             "耗电走原版公式：300% 即 9 倍",
             "白模建成时补写，绿模立即生效"]
    for i, note in enumerate(notes):
        text(d2, (770, 682 + i * 24), "· " + note, 13, HINT)

    canvas.convert("RGB").save("AutoMiner/docs/previews/large-miner-speed-preview.png")
    print("saved docs/previews/large-reuse-ui-preview.png")


main()
