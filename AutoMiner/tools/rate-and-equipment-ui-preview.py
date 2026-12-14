"""Static preview: equipment/filter cross-select and full rate display."""
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

OUT = Path(__file__).resolve().parents[1] / 'docs' / 'previews' / 'rate-and-equipment-ui-preview.png'
FONTS = Path('C:/Windows/Fonts')
BG = '#171c25'
PANEL = '#303741'
BAR = '#27303c'
INK = '#e5ecf3'
MUTED = '#b4c2d0'
EDGE = '#4b6275'
AMBER = '#ecc793'
BLUE = '#7ec4ff'


def main():
    image = Image.new('RGB', (1120, 520), BG)
    d = ImageDraw.Draw(image)

    def text(x, y, s, size=15, color=INK, *, bold=False, anchor='lt'):
        face = ImageFont.truetype(str(FONTS / ('msyhbd.ttc' if bold else 'msyh.ttc')), size)
        d.text((x, y), s, fill=color, font=face, anchor=anchor)

    def panel(x, y, w, h, fill=PANEL):
        d.rounded_rectangle((x, y, x + w - 1, y + h - 1), 7, fill=fill, outline=EDGE)

    def check(x, y, on, size=30):
        d.rectangle((x, y, x + size, y + size), outline=EDGE, fill=BAR)
        if on:
            d.line((x + 6, y + 16, x + 12, y + 22, x + 24, y + 8), fill=INK, width=2)

    text(30, 22, 'AutoMiner · 设备/矿种联动 + 产量完整显示', 23, bold=True)
    text(30, 58, '游戏外静态预览 · 不改窗口结构，只加一行设置和两个联动规则', 14, MUTED)

    # Equipment row and filter row, mirroring the live toolbar.
    panel(30, 96, 520, 150)
    text(46, 108, '设备与矿种联动', 15, bold=True)
    for i, (label, on) in enumerate((('大矿机', True), ('萃取站', False), ('采集器', False))):
        x = 46 + i * 74
        d.rectangle((x, 136, x + 34, 170), outline=EDGE, fill=(56, 70, 84) if on else BAR)
        text(x + 17, 153, label[:2], 13, INK if on else MUTED, anchor='mm')
    text(292, 138, '点萃取站 → 勾选油井', 13, AMBER)
    text(292, 158, '点油井 → 切到萃取站', 13, AMBER)
    for i, (label, on) in enumerate((('铁', False), ('铜', False), ('油', True))):
        x = 46 + i * 40
        d.rectangle((x, 186, x + 34, 220), outline=EDGE, fill=(56, 70, 84) if on else BAR)
        text(x + 17, 203, label, 13, INK if on else MUTED, anchor='mm')
    text(292, 194, '点大矿机 → 无固体勾选时全选固体', 13, MUTED)
    text(292, 214, '点任一固体 → 切回大矿机', 13, MUTED)

    # Rate formatting comparison.
    panel(570, 96, 520, 150)
    text(586, 108, '理论产量列', 15, bold=True)
    text(586, 136, '默认（K/M/G，两位小数）', 13, MUTED)
    text(586, 158, '2.14M /min', 17, INK)
    text(586, 188, '勾选「理论产量完整显示」', 13, MUTED)
    text(586, 210, '2,140,800 /min', 17, BLUE)

    # Settings excerpt: one new checkbox row.
    panel(30, 262, 1060, 120)
    text(46, 274, '行星批量采矿设置', 16, bold=True)
    text(420, 274, '铺设设置', 15, bold=True)
    for y, label, on in ((306, '大矿机按 300% 速度铺设', True), (338, '理论产量完整显示', False)):
        check(420, y, on)
        text(456, y + 7, label)
        if label.endswith('完整显示'):
            d.rounded_rectangle((412, y - 4, 880, y + 36), 5, outline=AMBER, width=2)
            text(892, y + 8, '新增 · 默认关闭', 13, AMBER)


    text(30, 398, '关闭时维持现在的 K/M/G 缩写；打开后显示完整数字并加千分位。默认关闭，现有表格不会突然变长。',
         14, INK)
    text(30, 422, '联动只在设备可用时自动切换；手动再点仍可取消勾选。', 14, INK)
    image.save(OUT)
    print(OUT.name)


if __name__ == '__main__':
    main()
