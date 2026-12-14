"""Static preview: the new auto-supply row inserted after the third checkbox."""
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

OUT = Path(__file__).resolve().parents[1] / 'docs' / 'previews' / 'settings-autosupply-ui-preview.png'
FONTS = Path('C:/Windows/Fonts')
BG = '#121722'
PANEL = '#2f3742'
BAR = '#28313d'
INK = '#e8eef5'
MUTED = '#b9c6d3'
EDGE = '#4d6478'
AMBER = '#ecc793'

ROWS = [
    ('check', '自动铺地基', '', True, False),
    ('check', '允许恢复掩埋矿物', '', True, False),
    ('check', '允许全球范围单点铺设', '', False, False),
    ('check', '自动搜索待铺设矿机', '', True, True),
    ('check', '启用更密小矿机覆盖', '', True, False),
    ('slider', '小矿机最低覆盖数', '3', False, False),
    ('check', '大矿机自动调整至300%', '', False, False),
    ('check', '启用大矿机矿点复用', '', True, False),
    ('check', '允许单点铺设拆除已有矿机', '', False, False),
    ('check', '允许批量铺设拆除已有矿机', '', False, False),
    ('check', '理论产量显示格式切换', '', True, False),
    ('slider', '列表行数', '32', False, False),
]


def main():
    image = Image.new('RGB', (1180, 790), BG)
    d = ImageDraw.Draw(image)

    def text(x, y, s, size=15, color=INK, *, bold=False, anchor='lt'):
        face = ImageFont.truetype(str(FONTS / ('msyhbd.ttc' if bold else 'msyh.ttc')), size)
        d.text((x, y), s, fill=color, font=face, anchor=anchor)

    def checkbox(x, y, size=24):
        d.rectangle((x, y, x + size, y + size), outline=EDGE, fill=BAR)
        d.line((x + 5, y + 13, x + 10, y + 18, x + 19, y + 6), fill=INK, width=2)

    def help(x, y, r=9):
        d.ellipse((x - r, y - r, x + r, y + r), outline=MUTED, width=1)
        text(x, y + 1, '?', 12, MUTED, anchor='mm')

    face = ImageFont.truetype(str(FONTS / 'msyh.ttc'), 15)
    text(30, 20, 'AutoMiner · 新增「自动搜索待铺设矿机」', 22, bold=True)
    text(30, 54, '游戏外静态预览 · 插在第 4 行，非 Unity 渲染', 14, MUTED)

    d.rounded_rectangle((30, 92, 1149, 690), 8, fill=PANEL, outline=EDGE)
    text(56, 110, '行星批量采矿设置', 18, bold=True)
    text(600, 110, '铺设设置', 17, bold=True)

    for i, label in enumerate(('打开或关闭面板', '自动铺设', '旋转萃取站')):
        y = 150 + i * 92
        text(56, y, label, 15)
        d.rectangle((86, y + 26, 260, y + 60), fill=BAR, outline=EDGE)
        text(173, y + 43, ('Ctrl+Q', 'Alt+Q', 'Alt+R')[i], 14, anchor='mm')
        d.rectangle((290, y + 26, 428, y + 60), fill=BAR, outline=EDGE)
        text(359, y + 43, '设为默认', 14, anchor='mm')
    text(56, 432, '点击录入框后按键盘键、鼠标中键或侧键；Esc 取消。', 13, MUTED)

    y = 148
    for kind, label, value, tip, fresh in ROWS:
        if kind == 'check':
            checkbox(600, y - 4)
            text(632, y + 2, label, 15)
            if tip:
                help(632 + d.textlength(label, font=face) + 14, y + 10)
            if fresh:
                d.rounded_rectangle((594, y - 8, 632 + d.textlength(label, font=face) + 30, y + 30), 5, outline=AMBER)
                text(960, y + 4, '新增 · 默认关', 13, AMBER)
            y += 34
            continue
        text(600, y, label, 15)
        d.rectangle((600, y + 24, 1000, y + 40), fill=BAR)
        d.rectangle((600, y + 24, 720, y + 40), fill='#7e93a8')
        d.rectangle((700, y + 14, 750, y + 50), fill='#e7edf4')
        text(725, y + 32, value, 13, '#1b2430', anchor='mm')
        y += 50

    text(30, 712, '问号文案：开启后，当前星球上未供料的采矿虚影会自动从机甲背包、储物箱、制造台产物、传送带和行星物流塔补足建筑物品；只补料，不秒建，完工仍交给无人机。',
         14, INK)
    text(30, 740, '白模不会计入“已有几台矿机”，也不影响双机铺设算法。', 14, INK)
    image.save(OUT)
    print(OUT.name)


if __name__ == '__main__':
    main()
