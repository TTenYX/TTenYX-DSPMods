"""Static preview: the auto-supply toggle moved to the main window row."""
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

OUT = Path(__file__).resolve().parents[1] / 'docs' / 'previews' / 'mainrow-autosupply-preview.png'
FONTS = Path('C:/Windows/Fonts')
BG = '#141a24'
PANEL = '#2f3742'
BAR = '#28313d'
INK = '#e8eef5'
MUTED = '#b9c6d3'
EDGE = '#4d6478'
AMBER = '#ecc793'


def main():
    image = Image.new('RGB', (1180, 470), BG)
    d = ImageDraw.Draw(image)

    def text(x, y, s, size=15, color=INK, *, bold=False, anchor='lt'):
        face = ImageFont.truetype(str(FONTS / ('msyhbd.ttc' if bold else 'msyh.ttc')), size)
        d.text((x, y), s, fill=color, font=face, anchor=anchor)

    def row(y, enabled):
        d.rounded_rectangle((30, y, 1149, y + 56), 6, fill=ROW, outline=EDGE)
        for i, label in enumerate(('AM', 'OE', 'OC')):
            x = 44 + i * 34
            d.rectangle((x, y + 14, x + 28, y + 42), fill=(58, 70, 84) if i == 0 else BAR, outline=EDGE)
            text(x + 14, y + 28, label, 11, MUTED, anchor='mm')
        d.rectangle((150, y + 14, 242, y + 42), fill=BAR, outline=EDGE)
        text(196, y + 28, '批量铺设', 13, anchor='mm')
        d.rectangle((270, y + 14, 422, y + 42), fill=BAR, outline=EDGE)
        text(346, y + 28, '密铺当前采矿机', 13, anchor='mm')
        d.rectangle((1004, y + 14, 1132, y + 42), fill=(58, 70, 84) if enabled else BAR, outline=EDGE)
        text(1068, y + 28, '自动补料：开' if enabled else '自动补料：关', 13, INK if enabled else MUTED, anchor='mm')

    ROW = '#262f3a'
    text(30, 20, 'AutoMiner · 自动补料开关移到主面板', 22, bold=True)
    text(30, 54, '游戏外静态预览 · 设备行右对齐，非 Unity 渲染', 14, MUTED)

    text(30, 92, '关（默认）', 14, MUTED)
    row(118, False)
    text(30, 200, '开', 14, MUTED)
    row(226, True)
    d.rounded_rectangle((998, 220, 1138, 292), 5, outline=AMBER)
    text(760, 300, '右对齐 · 点击切换，悬停显示说明', 13, AMBER)

    text(30, 350, '设置窗里不再有这一行；开关状态仍在 cfg（Placement/AutoSupplyPendingMiners），关掉即立刻停止补料与飞行。',
         14, INK)
    text(30, 378, '同时生效：大矿机 300% 现在对手动摆放的大矿机也生效；单点大矿机不再因手为空而被中途丢弃。',
         14, INK)
    image.save(OUT)
    print(OUT.name)


if __name__ == '__main__':
    main()
