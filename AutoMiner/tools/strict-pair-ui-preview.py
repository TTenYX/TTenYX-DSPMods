"""Static preview of the existing AutoMiner controls with strict-pair copy."""
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

OUT = Path(__file__).resolve().parents[1] / 'docs' / 'previews' / 'strict-pair-ui-preview.png'
FONTS = Path('C:/Windows/Fonts')
BG = '#171c25'
PANEL = '#303741'
BAR = '#27303c'
INK = '#e5ecf3'
MUTED = '#b4c2d0'
EDGE = '#4b6275'
AMBER = '#ecc793'


def main():
    image = Image.new('RGB', (994, 494), BG)
    d = ImageDraw.Draw(image)

    def text(x, y, s, size=15, color=INK, *, bold=False, anchor='lt'):
        face = ImageFont.truetype(str(FONTS / ('msyhbd.ttc' if bold else 'msyh.ttc')), size)
        d.text((x, y), s, fill=color, font=face, anchor=anchor)

    def panel(x, y, width, height, fill=PANEL):
        d.rounded_rectangle((x, y, x + width - 1, y + height - 1), 7, fill=fill, outline=EDGE)

    text(34, 25, 'AutoMiner · 双机寻优', 24, bold=True)
    text(34, 62, '游戏外静态预览 · 只修改提示与确认文案，不改原有布局', 14, MUTED)

    # Options excerpt from the 640 px window: 282 px right column, 32 px rows.
    panel(34, 102, 640, 148)
    text(58, 120, '行星批量采矿设置', 17, bold=True)
    text(368, 120, '铺设设置', 15, bold=True)
    for y, label in ((150, '大矿机复用矿点（每簇 2 台）'), (182, '大矿机按 300% 速度铺设')):
        d.rectangle((368, y, 399, y+31), outline=EDGE)
        d.line((376, y+16, 382, y+22, 391, y+10), fill=INK, width=2)
        text(400, y+7, label)
        if y == 150:
            d.ellipse((615, y+7, 633, y+25), outline=AMBER)
            text(624, y+16, '?', 12, AMBER, anchor='mm')
    panel(637, 145, 323, 105, BAR)
    text(653, 157, '大矿机复用矿点（每簇 2 台）', 14, bold=True)
    for i, line in enumerate(('只铺通过原版检查的双机。先比总绑定点次，',
                              '同分比共享矿点。搜索可取消；目标簇的孤立',
                              '单台可能重排，勾选本身不拆除。')):
        text(653, 181 + 18*i, line, 13)

    # Existing mode line and stock message box, cropped to the affected controls.
    panel(34, 275, 400, 66, BAR)
    text(50, 288, '双机寻优 · 可能重排孤立单台，须确认', 14)
    text(50, 314, '仍使用原有停止按钮；没有新增布局项。', 12, MUTED)

    panel(458, 275, 502, 185)
    text(479, 291, '确认双机铺设', 19, AMBER, bold=True)
    lines = ('将在「Giausar Ⅲ」为已选矿簇搜索双机。',
             '只有合法双机通过预验后，才会替换符合条件的孤立大矿机。',
             '已完成的拆除不可撤销。')
    for i, line in enumerate(lines):
        text(479, 327 + i*21, line, 14)
    for x, label, width in ((706, '取消', 100), (818, '确认铺设', 120)):
        panel(x, 413, width, 29, BAR)
        text(x+width/2, 427, label, 14, anchor='mm')
    image.save(OUT)
    print(OUT.name)


if __name__ == '__main__':
    main()
