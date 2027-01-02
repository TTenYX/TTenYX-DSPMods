"""Static (non-Unity) preview for the approved deposit-grid-coverage UI.

All coordinates come from BatchPanelLayout: the settings window is 640 wide and
its height grows from 495 to 583 after the two new rows (checkbox + supply mode).
The board itself is drawn at 1.4x so the 15 px labels stay readable.
"""
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

OUT = Path(__file__).resolve().parents[1] / "docs" / "previews" / "power-grid-ui-preview.png"
FONTS = Path("C:/Windows/Fonts")
BG = "#121722"
PANEL = "#2f3742"
BAR = "#28313d"
ROW = "#262f3a"
INK = "#e8eef5"
MUTED = "#b9c6d3"
EDGE = "#4d6478"
AMBER = "#ecc793"
SELECTED = "#3c4d5e"

S = 1.4  # settings-window scale


def main():
    board_w, board_h = 1280, 1620
    image = Image.new("RGB", (board_w, board_h), BG)
    d = ImageDraw.Draw(image)

    def face(size, bold=False):
        return ImageFont.truetype(str(FONTS / ("msyhbd.ttc" if bold else "msyh.ttc")), int(round(size)))

    def text(x, y, s, size=15, color=INK, *, bold=False, anchor="lt"):
        d.text((x, y), s, fill=color, font=face(size, bold), anchor=anchor)

    def box(x, y, w, h, fill=BAR, outline=EDGE, width=1, radius=0, **kw):
        if radius:
            d.rounded_rectangle((x, y, x + w, y + h), radius=radius, fill=fill, outline=outline, width=width)
        else:
            d.rectangle((x, y, x + w, y + h), fill=fill, outline=outline, width=width)

    def checkbox(x, y, size, on=True):
        box(x, y, size, size, fill=BAR, outline=EDGE, width=1)
        if on:
            d.line((x + size * 0.22, y + size * 0.52, x + size * 0.42, y + size * 0.72, x + size * 0.8, y + size * 0.24),
                   fill=INK, width=max(2, int(size * 0.09)))

    def help_icon(x, y, size):
        d.ellipse((x, y, x + size, y + size), outline=MUTED, width=1)
        text(x + size / 2, y + size / 2 + 1, "?", size * 0.68, MUTED, anchor="mm")

    # ------------------------------------------------------------------ title
    text(40, 24, "AutoMiner · 矿簇自动电网覆盖", 28, bold=True)
    text(40, 66, "游戏外静态预览 · 非 Unity／游戏内渲染 · 示例数据，非实机截图", 15, MUTED)

    # ------------------------------------------------------ 1 main equipment row
    text(40, 112, "1  主面板设备行（918 宽）— 新增「补齐电网」按钮", 18, bold=True)
    rx, ry, rw, rh = 40, 148, 1180, 70
    box(rx, ry, rw, rh, fill=ROW, outline=EDGE, radius=6)
    k = rw / 870.0  # row is laid out in 870 design units

    for i, label in enumerate(("矿机", "油站", "采集")):
        x = rx + (5 + i * 34) * k
        box(x, ry + 14, 28 * k, 42, fill=(58, 70, 84) if i == 0 else BAR, outline=EDGE)
        text(x + 14 * k, ry + 35, label, 13, INK if i == 0 else MUTED, anchor="mm")

    for label, left, width in (
        ("批量铺设", 115, 92),
        ("密铺当前采矿机", 253, 152),
    ):
        x = rx + left * k
        box(x, ry + 14, width * k, 42, fill=BAR, outline=EDGE)
        text(x + width * k / 2, ry + 35, label, 14, INK, anchor="mm")

    gx = rx + 413 * k
    gw = 92 * k
    box(gx, ry + 14, gw, 42, fill=(67, 82, 98), outline=AMBER, width=2)
    text(gx + gw / 2, ry + 35, "补齐电网", 14, INK, anchor="mm")
    text(gx + gw + 10, ry + 19, "新增", 13, AMBER)

    ax = rx + (870 - 176 - 2) * k
    box(ax, ry + 14, 176 * k, 42, fill=BAR, outline=EDGE)
    text(ax + 88 * k, ry + 35, "自动前往待建造矿机：关", 13, MUTED, anchor="mm")

    text(40, 232,
         "「补齐电网」与当前选中的矿机类型无关：给全星旧矿簇与手摆矿机补电，并把本星球所有现存独立电网并成一张。",
         14, MUTED)
    text(40, 256,
         "开启「自动给矿簇补电」后，单点、批量、密铺提交后都会自动给本轮矿簇补电并接入最近的现有电网（不新增按钮）。",
         14, MUTED)

    # ------------------------------------------------------------ 2 settings
    text(40, 304, "2  行星批量采矿设置（640 × 583；此处 1.4×）— 底部新增开关与供电模式", 18, bold=True)
    ox, oy = 40, 342
    ww, wh = int(640 * S), int(583 * S)
    d.rounded_rectangle((ox, oy, ox + ww, oy + wh), radius=10, fill=PANEL, outline=EDGE, width=1)
    d.rectangle((ox + 1, oy + 1, ox + ww - 2, oy + int(56 * S)), fill="#343e4a")
    text(ox + 24 * S, oy + 28 * S, "行星批量采矿设置", 18 * S, bold=True, anchor="lm")
    d.line((ox + ww - 34 * S, oy + 22 * S, ox + ww - 20 * S, oy + 36 * S), fill=INK, width=2)
    d.line((ox + ww - 20 * S, oy + 22 * S, ox + ww - 34 * S, oy + 36 * S), fill=INK, width=2)

    y0 = oy + 56 * S
    left = ox + 24 * S
    col = 282 * S
    right = ox + 334 * S
    d.line((right - 14 * S, y0 + 4 * S, right - 14 * S, oy + wh - 20 * S), fill=(255, 255, 255, 34), width=1)

    # Left column: shortcuts (unchanged; abbreviated rendering of the same grid).
    text(left, y0, "快捷键", 17 * S, bold=True)
    for i, (label, key) in enumerate((("打开或关闭面板", "Ctrl+Q"), ("自动铺设", "Alt+Q"), ("旋转萃取站", "Alt+R"))):
        yy = y0 + (31 + i * 62) * S
        text(left, yy, label, 15 * S)
        box(left + 20 * S, yy + 25 * S, 120 * S, 30 * S, fill=BAR, outline=EDGE, radius=3)
        text(left + 80 * S, yy + 40 * S, key, 14 * S, anchor="mm")
        box(left + 160 * S, yy + 25 * S, 80 * S, 30 * S, fill=(128, 110, 96), outline=EDGE, radius=3)
        text(left + 200 * S, yy + 40 * S, "设为默认", 12 * S, anchor="mm")
    text(left, y0 + 225 * S, "点击录入框后按键盘键、鼠标中键或侧键；", 13 * S, MUTED)
    text(left, y0 + 245 * S, "Esc 取消。", 13 * S, MUTED)

    # Right column: placement settings, in BatchPanelLayout order.
    text(right, y0, "铺设设置", 17 * S, bold=True)
    check_top = 27
    pitch = 32
    size = 32
    entries = [
        (check_top + 0 * pitch, "自动铺地基", True, True),
        (check_top + 1 * pitch, "允许恢复掩埋矿物", True, True),
        (check_top + 2 * pitch, "允许全球范围单点铺设", True, False),
        (check_top + 3 * pitch, "启用更密小矿机覆盖", False, True),
    ]
    for top, label, on, tip in entries:
        checkbox(right, y0 + top * S, size * S, on)
        text(right + 32 * S, y0 + top * S + 3 * S, label, 15 * S)
        if tip:
            help_icon(right + (32 + len(label) * 15 + 8) * S, y0 + top * S + 7 * S, 16 * S)

    def slider(top, label, value):
        text(right, y0 + top * S, label, 14 * S)
        track_y = y0 + (top + 23) * S + 6 * S
        d.rounded_rectangle((right, track_y, right + col * 0.8, track_y + 8 * S), radius=4 * S, fill=BAR)
        d.rounded_rectangle((right, track_y, right + col * 0.8 * (value / 32 if value > 15 else value / 15), track_y + 8 * S),
                            radius=4 * S, fill="#7e93a8")
        kx = right + col * 0.8 * (value / 32 if value > 15 else value / 15)
        d.rounded_rectangle((kx - 12 * S, track_y - 8 * S, kx + 12 * S, track_y + 16 * S), radius=3 * S, fill="#e7edf4")
        text(kx, track_y + 4 * S, str(value), 13 * S, "#1b2430", anchor="mm")

    slider(155, "小矿机最低覆盖数", 4)
    for top, label, on, tip in (
        (check_top + 178, "大矿机自动调整至300%", True, False),
        (check_top + 210, "启用大矿机矿点复用", True, True),
        (check_top + 242, "允许单点铺设拆除已有矿机", False, False),
        (check_top + 274, "允许批量铺设拆除已有矿机", False, False),
        (check_top + 306, "理论产量显示格式切换", False, False),
    ):
        checkbox(right, y0 + top * S, size * S, on)
        text(right + 32 * S, y0 + top * S + 3 * S, label, 15 * S)
        if tip:
            help_icon(right + (32 + len(label) * 15 + 8) * S, y0 + top * S + 7 * S, 16 * S)
    slider(365, "列表行数", 20)

    # New rows: checkbox (default on) + supply mode (A default).
    new_check_top = 421
    checkbox(right, y0 + new_check_top * S, size * S, True)
    text(right + 32 * S, y0 + new_check_top * S + 3 * S, "自动给矿簇补电", 15 * S)
    help_icon(right + (32 + 8 * 15 + 8) * S, y0 + new_check_top * S + 7 * S, 16 * S)

    mode_label_top = 453
    text(right, y0 + mode_label_top * S, "供电模式", 14 * S)
    mode_top = 473
    half = (col - 6 * S) / 2
    for i, (label, on) in enumerate((("A 电力感应塔", True), ("B 卫星配电站", False))):
        bx = right + i * (half + 6 * S)
        by = y0 + mode_top * S
        box(bx, by, half, 30 * S, fill=SELECTED if on else BAR,
            outline=AMBER if on else EDGE, width=2 if on else 1, radius=3)
        text(bx + half / 2, by + 15 * S, label, 13.5 * S, INK if on else MUTED, anchor="mm")

    # Callouts in the free margin to the right of the settings window.
    nx = ox + ww + 18
    text(nx, y0 + new_check_top * S + 2 * S, "新增 · 默认开", 14, AMBER)
    text(nx, y0 + mode_top * S + 4 * S, "新增 · 默认 A", 14, AMBER)
    text(nx, y0 + mode_top * S + 28 * S, "选 B 后连桥接也用卫星配电站", 13, MUTED)
    text(nx, y0 + mode_top * S + 50 * S, "A  2201：覆盖 10.5 m／连接 22.5 m", 13, MUTED)
    text(nx, y0 + mode_top * S + 70 * S, "B  2212：覆盖 26.5 m／连接 53.5 m", 13, MUTED)

    # ------------------------------------------------- 3 read-only estimate dialog
    dy = oy + wh + 44
    text(40, dy, "3  点「补齐电网」→ 只读预估确认（数字为示例）", 18, bold=True)
    qx, qy, qw, qh = 40, dy + 42, 780, 236
    d.rounded_rectangle((qx, qy, qx + qw, qy + qh), radius=8, fill="#242d38", outline=EDGE, width=1)
    text(qx + 24, qy + 18, "补齐电网？", 20, bold=True)
    lines = [
        ("当前星球：3 个矿簇待补电，共 5 台矿机未覆盖", INK),
        ("现存电网：4 张 → 并成 1 张", INK),
        ("预计新增：电力感应塔 18 个（覆盖 12 · 桥接 6）", INK),
        ("按当前库存：3 个可排绿模，15 个排白模", MUTED),
    ]
    for i, (line, color) in enumerate(lines):
        text(qx + 24, qy + 58 + i * 30, line, 15, color)
    box(qx + qw - 300, qy + qh - 48, 120, 30, fill=BAR, outline=EDGE, radius=3)
    text(qx + qw - 240, qy + qh - 32, "返回", 14, anchor="mm")
    box(qx + qw - 168, qy + qh - 48, 144, 30, fill=(114, 90, 64), outline=AMBER, width=2, radius=3)
    text(qx + qw - 96, qy + qh - 32, "确认补齐", 14, INK, anchor="mm")

    text(844, dy + 52, "确认前只读，不动任何建筑。", 15, AMBER)
    text(844, dy + 78, "确认后才开始施工；仍可取消。", 15, AMBER)
    text(844, dy + 114, "· 待补电矿簇数 / 要并的电网数", 13, MUTED)
    text(844, dy + 138, "· 预计新增节点数 / 耗材", 13, MUTED)
    text(844, dy + 162, "· 缺料按矿机规则排白模", 13, MUTED)

    text(40, dy + 300,
         "覆盖判据：每台矿机都在某个电力节点的覆盖半径内，且覆盖它的节点同属一张网；不检查发电容量，也不自动建发电机。",
         14, MUTED)
    text(40, dy + 326,
         "自动补电只接入本轮矿簇最近的现有电网；全星并网只由「补齐电网」按钮做。不拆、不改已有电力节点与接线。",
         14, MUTED)
    text(40, dy + 352, "本图为游戏外静态预览，不能代替实机验收。", 14, MUTED)

    image.save(OUT)
    print(OUT)
    print(image.size)


if __name__ == "__main__":
    main()
