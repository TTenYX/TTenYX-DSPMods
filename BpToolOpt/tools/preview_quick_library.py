"""Review plate for the second Quick Blueprint Library design; no game I/O."""
from functools import lru_cache
from PIL import Image, ImageDraw, ImageFilter

from preview_quick_blueprints import ART, OUT, S, Sheet, p

TITLE = '快速蓝图库'
MENU = '添加到快速蓝图库'
W, TOP, SIDE, CARD_W, CARD_H, DX, DY = 596, 58, 28, 100, 110, 110, 120
HEADER_STEP, ROW_TOP, ROW_CONTROL = 28, 35, 16
INK, DIM, EDGE, GOLD = '#eaf3f9', '#9aadb9', '#a9ecf1', '#ffc761'
BG, SEAM, GLASS = '#101920', '#344752', '#333b4ee9'
CARDS = [
    ('原矿分拣', 'mining-drill'), ('物流枢纽', 'interstellar-logistic-station'),
    ('铁板熔炼', 'smelter-2'), ('引力矩阵', 'lab-2'), ('基础炼油', 'oil-refinery'),
    ('2160 蓝矩阵\n循环产线', 'lab'), ('高级化工\n模块单元', 'chemical-plant-2'),
    ('增产剂', 'chemical-plant'), ('抽水站', 'water-pump'), ('量子芯片', 'assembler-4'),
]


@lru_cache(maxsize=20)
def icon(name):
    with Image.open(ART / f'item_{name}.png') as img:
        return img.convert('RGBA').resize(p(61, 61), Image.Resampling.LANCZOS)


def card(page, x, y, data=None, focused=False):
    if not data:
        page.box(x, y, CARD_W, CARD_H, '#252c3a', '#576578')
        page.line((x+44, y+55, x+56, y+55), '#8cb9cc', 1.4)
        page.line((x+50, y+49, x+50, y+61), '#8cb9cc', 1.4)
        return
    label, name = data
    page.box(x, y, CARD_W, CARD_H, '#157cbe', '#7dbfea')
    page.box(x+3, y+3, CARD_W-6, CARD_H-6, '#1468aa', '#a2dfff', .7)
    for xx in range(8, 98, 8):
        page.line((x+xx, y+4, x+xx, y+106), '#438ec4', .4)
    for yy in range(8, 108, 8):
        page.line((x+4, y+yy, x+96, y+yy), '#438ec4', .4)
    for r in (21, 35):
        page.d.ellipse(p(x+50-r, y+52-r, x+50+r, y+52+r), outline='#57a0d3', width=1)
    page.im.alpha_composite(icon(name), p(x+19.5, y+10))
    lines = label.splitlines()
    for i, line in enumerate(lines):
        yy = y+100-(len(lines)-1-i)*15
        page.tx(x+50.7, yy+1, line, 13, '#1e3350', 'mm', limit=90)
        page.tx(x+50, yy, line, 13, '#f2f8fa', 'mm', limit=90)
    if focused:
        page.box(x-1, y-1, CARD_W+2, CARD_H+2, None, '#b5f6ff', 1.2)


def pin(a, x, y, state):
    c = {'off': '#aeb1bd', 'hover': '#d0d1da', 'on': GOLD}[state]
    # PF footprint: 20x20 icon area inside a transparent 22x22 hit zone.
    a.box(x-6, y-7.2, 12, 2.6, c)
    a.box(x-3, y-5, 6, 5, c)
    a.box(x-5, y-.2, 10, 2.8, c)
    a.poly((x-1.1, y+2.4, x+1.1, y+2.4, x, y+8.4), c)


def shelf(rows, pinned=False, appended=False, *, max_rows=4):
    h = TOP + CARD_H + SIDE + (rows-1)*DY
    a = Sheet(W, h)
    outline = (15,38,36,12,162,12,203,HEADER_STEP,W-19,HEADER_STEP,W-15,32,W-15,h-19,W-19,h-15,19,h-15,15,h-19)
    a.poly(tuple(v+3*(i%2) for i,v in enumerate(outline)), '#00060cd0')
    a.im = a.im.filter(ImageFilter.GaussianBlur(5*S))
    a.d = ImageDraw.Draw(a.im)
    a.poly(outline, GLASS, '#8c9aad', .9)
    a.line((15,55,15,38,36,12,55,12), EDGE, 1.3)
    a.line((15,h-30,15,h-19,19,h-15,31,h-15), EDGE, 1.3)
    a.line((W-44,h-15,W-28,h-15,W-15,h-25), EDGE, 1.3)
    a.tx(36,36,TITLE,16,INK,limit=84)
    pin(a,132,36,'on' if pinned else 'off')
    cy = ROW_TOP + ROW_CONTROL / 2
    for bx, disabled, plus in [(W-161, rows==1, False),(W-100, rows==max_rows, True)]:
        a.box(bx, ROW_TOP, ROW_CONTROL, ROW_CONTROL, '#243442' if not disabled else '#323c4a')
        col = '#a5d3e6' if not disabled else '#798490'
        a.line((bx+4,cy,bx+12,cy),col,1)
        if plus:
            a.line((bx+8,cy-4,bx+8,cy+4),col,1)
    a.tx(W-122.5,cy,f'{rows} 行',12,INK,'mm')
    q = W-50
    a.poly((q-19,28,q-10,16,q+10,16,q+19,28,q+10,40,q-10,40),'#344555',EDGE,1)
    a.line((q-5,23,q+5,33),EDGE,1.3)
    a.line((q+5,23,q-5,33),EDGE,1.3)
    for i in range(rows*5):
        card(a,SIDE+(i%5)*DX,TOP+(i//5)*DY,CARDS[i] if i < (6 if appended else 5) else None,appended and i==5)
    return a


def board():
    sheet = Sheet(1360, 818, BG)
    sheet.tx(31,39,TITLE,27,INK)
    sheet.tx(1329,39,'静态预览  /  模拟游戏界面',15,DIM,'rm')
    sheet.line((31,75,1329,75),SEAM)
    sheet.tx(31,108,'默认 1 行 · 每行 5 张',18,INK)
    sheet.tx(653,108,'596 × 196',14,DIM,'rm')
    sheet.box(31,129,622,207,'#242e39')
    sheet.put(shelf(1),44,128)

    sheet.tx(31,370,'第一行满后 · 右键添加的结果',18,INK)
    sheet.tx(653,370,'596 × 316',14,DIM,'rm')
    sheet.box(31,391,622,329,'#242e39')
    sheet.put(shelf(2,pinned=True,appended=True),44,389)
    sheet.tx(31,741,'自动展开下一行，填入首个空位。最多 4 行，不覆盖已有蓝图。',15,DIM)

    sheet.tx(689,108,'原版蓝图库 · 右键蓝图',18,INK)
    sheet.box(689,129,640,251,'#213044','#455b69')
    sheet.box(689,129,640,39,'#293a51')
    sheet.tx(1009,148,'蓝图库',16,INK,'mm')
    for i in range(5):
        card(sheet,711+i*DX,186,CARDS[i+5],i==0)
    sheet.box(773,264,205,38,'#101c28','#618ba6')
    sheet.box(776,267,199,32,'#345567')
    sheet.tx(788,283,MENU,14,INK,limit=174)
    sheet.poly((758,244,758,260,762,255,767,260,769,258,764,253,773,253),'#eaf7fc','#213447')
    sheet.tx(711,335,'点击菜单项，只添加快捷引用，原蓝图不移动。',14,DIM)

    sheet.tx(689,421,'原版卡片与浮窗卡片',18,INK)
    sheet.tx(748,458,'原版',14,DIM,'mm')
    sheet.tx(881,458,'浮窗',14,DIM,'mm')
    card(sheet,698,477,CARDS[5])
    card(sheet,831,477,CARDS[5])
    sheet.tx(971,510,'同一套图标布局与名称折行。',15,INK)
    sheet.tx(971,543,'不再另画粗体或截成省略号。',15,DIM)
    sheet.line((689,625,1329,625),SEAM)
    for i,(key,label) in enumerate([('off','未置顶'),('hover','悬停'),('on','置顶')]):
        xx=721+i*198
        pin(sheet,xx,669,key)
        sheet.tx(xx+22,669,label,15,INK if key!='on' else GOLD)
    sheet.line((31,776,1329,776),SEAM)
    sheet.tx(31,795,'示例数据 · 游戏外静态预览，非 Unity／游戏内渲染',14,DIM)
    sheet.tx(1329,795,'尺寸为游戏 UI 单位',14,DIM,'rm')
    assert SIDE+4*DX+CARD_W == W-SIDE and TOP+CARD_H+SIDE == 196
    assert ROW_TOP - HEADER_STEP == TOP - (ROW_TOP + ROW_CONTROL) == 7
    assert W - 100 + ROW_CONTROL < W - 50 - 19
    sheet.save('快速蓝图库-第二轮静态预览')


if __name__ == '__main__':
    OUT.mkdir(exist_ok=True, parents=True)
    board()
