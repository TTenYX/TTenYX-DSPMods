"""Static review sheet only. No game, player blueprints or save data required."""
from functools import lru_cache
from pathlib import Path
from PIL import Image, ImageDraw, ImageFont, ImageFilter

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / 'docs' / 'previews'
ART = ROOT / 'tools' / 'batch-settings-preview-icons'
S = 3
ICE, WHITE, GRAY, GOLD = '#95dafa', '#e8f3fa', '#a3bccd', '#ffc977'
SLOTS = [('铁板熔炼', 'smelter-2'), ('星际物流', 'interstellar-logistic-station'),
         ('矩阵研究', 'lab'), ('导弹防线', 'turret-missile'), ('抽水站', 'water-pump'),
         ('原油开采', 'oil-extractor'), ('基础炼油', 'oil-refinery'), ('高级化工', 'chemical-plant-2'),
         ('引力矩阵', 'lab-2'), ('粒子对撞', 'hadron-collider'), ('起步采矿', 'mining-drill'),
         ('铜板熔炼', 'smelter'), ('钢材冶炼', 'smelter-3'), ('磁线圈', 'assembler-1'),
         ('处理器', 'assembler-3'), ('高斯防线', 'turret-gauss'), ('增产剂', 'chemical-plant'),
         ('电动机', 'assembler-2'), ('量子芯片', 'assembler-4')]


def geom(n):
    return max(304, 50 + min(n, 5)*74), 84 + ((n+4)//5)*82


@lru_cache(None)
def font(px, bold):
    return ImageFont.truetype('C:/Windows/Fonts/' + ('msyhbd.ttc' if bold else 'msyh.ttc'), round(S*px))


def p(*coords):
    return tuple(round(c*S) for c in coords)


class Sheet:
    def __init__(self, w, h, fill=None):
        self.im = Image.new('RGBA', p(w, h), fill)
        self.d = ImageDraw.Draw(self.im)

    def tx(self, x, y, s, size=15, col=WHITE, anchor='lm', bold=False, limit=None):
        f = font(size, bold)
        if limit:
            assert self.d.textlength(s, font=f) <= limit*S, s
        self.d.text(p(x, y), s, fill=col, font=f, anchor=anchor, stroke_width=0)

    def box(self, x, y, w, h, fill, edge=None, stroke=1):
        self.d.rectangle(p(x, y, x+w, y+h), fill=fill, outline=edge, width=max(1, round(stroke*S)))

    def line(self, coords, color, width=1):
        self.d.line(p(*coords), fill=color, width=max(1, round(width*S)), joint='curve')

    def poly(self, coords, fill, edge=None, width=1):
        self.d.polygon(p(*coords), fill, outline=edge, width=round(width*S))

    def put(self, obj, x, y, scale=1):
        im = obj.im
        if scale != 1:
            im = im.resize((round(im.width*scale), round(im.height*scale)), Image.Resampling.LANCZOS)
        self.im.alpha_composite(im, p(x, y))

    def save(self, name):
        img = self.im.convert('RGB').resize((self.im.width//S, self.im.height//S), Image.Resampling.LANCZOS)
        img.save(OUT / (name + '.png'))


def field(a, x, y, w, h):
    # A faint slope/grid behind the glass separates game UI from editorial labels.
    bg = Sheet(w, h, '#172b3b')
    for i in range(h):
        bg.line((0, i, w, i), (19+int(i*14/h), 49+int(i*25/h), 76+int(i*10/h)), 1.5)
    for j in range(-h, w+h, 35):
        bg.line((j, 0, j-h*.38, h), '#345769', .5)
    for j in range(-h, h+40, 30):
        bg.line((0, j, w, j+w*.15), '#345769', .5)
    bg.line((0, h*.82, w*.64, h*.82+w*.096, w*.87, h*.82+w*.096-.22*h), '#4d817f', 1)
    a.put(bg, x, y)


def tile(a, x, y, data, focus=False, missing=False):
    if focus:
        a.box(x-2, y-2, 72, 80, '#2d6384', '#a0eaff', 1.5)
    if not data:
        a.box(x, y, 68, 76, '#192632', '#5b7485' if not focus else '#7cc8e6')
        a.line((x+24, y+38, x+44, y+38), ICE if focus else GRAY, 2)
        a.line((x+34, y+28, x+34, y+48), ICE if focus else GRAY, 2)
        return
    name, icon = data
    a.box(x, y, 68, 76, '#433731' if missing else '#2166a6', GOLD if missing else '#65b6fe')
    grid = '#5d4e40' if missing else '#3b80bf'
    for j in range(5, 68, 8):
        a.line((x+j, y+1, x+j, y+74), grid, .5)
    for j in range(5, 75, 8):
        a.line((x+1, y+j, x+67, y+j), grid, .5)
    a.box(x+3, y+3, 62, 70, None, '#9b754c' if missing else '#589bd6', .65)
    if missing:
        a.poly((x+34,y+11,x+51,y+42,x+17,y+42), '#433731', GOLD, 1.7)
        a.tx(x+34, y+31, '!', 18, GOLD, 'mm', True)
    else:
        with Image.open(ART / ('item_'+icon+'.png')) as f:
            art = f.convert('RGBA').resize(p(48,48), Image.Resampling.LANCZOS)
        a.im.alpha_composite(art, p(x+10, y+4))
    a.tx(x+34, y+62, name, 13, '#17293a', 'mm', True)
    a.tx(x+34, y+61, name, 13, GOLD if missing else WHITE, 'mm', True, 62)


def window(n=5, picking=False, pin=True, focus=-1, menu=False):
    w, h = geom(n)
    if picking:
        h += 38
    a = Sheet(w, h)
    outline = [15,42,32,25,w-19,25,w-15,29,w-15,h-20,w-20,h-15,19,h-15,15,h-19,15,42]
    shadow = Sheet(w, h)
    shadow.poly([v+4*(i%2) for i,v in enumerate(outline)], '#060b12ce')
    a.im = shadow.im.filter(ImageFilter.GaussianBlur(5*S))
    a.d = ImageDraw.Draw(a.im)
    a.poly(outline, '#1c252ff9', '#516977')
    a.line((15,48,15,42,32,25,53,25), '#bceefa', 1.4)
    a.line((15,h-29,15,h-19,19,h-15,33,h-15), '#bceefa', 1.4)
    a.line((w-43,h-15,w-29,h-15,w-15,h-29), '#bceefa', 1.4)
    a.tx(31, 43, '常用蓝图', 17, WHITE, bold=True)
    z = 120
    a.poly((z,38,z+7,31,z+10,34,z+9,36,z+12,41,z+14,41,z+16,43,z+8,51,z+6,49,z+6,47,z+1,44,z-1,45,z-4,42), GOLD if pin else GRAY)
    a.line((z+4,45,z-2,51), GOLD if pin else GRAY, 1.8)
    for l, plus in [(w-151, False), (w-93, True)]:
        ink = '#677e8a' if (n==20 if plus else n==2) else ICE
        a.box(l, 31, 24, 23, '#2e4354')
        a.line((l+6,42.5,l+18,42.5), ink, 1.5)
        if plus:
            a.line((l+12,36.5,l+12,48.5), ink, 1.5)
    a.tx(w-110,42, str(n),15, WHITE,'mm',True)
    q = w-50
    a.poly((q-19,25,q-9,12,q+9,12,q+19,25,q+9,38,q-9,38), '#203441', '#adf0f8', 1.3)
    a.line((q-5,20,q+5,30), '#b4f4f9', 1.6)
    a.line((q+5,20,q-5,30), '#b4f4f9', 1.6)
    for i in range(n):
        x, y = 28+(i%5)*74, 62+(i//5)*82
        tile(a, x, y, SLOTS[i] if i < (4 if n==5 else len(SLOTS)) else None, i==focus, n==20 and i==12)
    if picking:
        a.tx(28,h-46, '第 5 格  /  抽水站', 13, ICE, limit=158)
        for xx, label, ww, color in [(w-208,'取消',60,'#314354'),(w-142,'绑定到此格',114,'#377da5')]:
            a.box(xx,h-59,ww,27,color)
            a.tx(xx+ww/2,h-46,label,14, WHITE,'mm')
    if menu:
        a.box(250, 273, 142, 70, '#0b131cfb', '#6594b1')
        a.box(253, 276, 136, 31, '#305674')
        a.tx(267,291,'重新绑定',14)
        a.tx(267,324,'移除快捷项',14,GOLD)
    return a


def heading(a, w, title, hint):
    a.box(34, 33, 4, 28, ICE)
    a.tx(52,46, title,25,WHITE,bold=True)
    a.tx(w-34,47, 'BlueprintPlus   /   '+hint, 15, GRAY, 'rm')
    a.line((34,82,w-34,82),'#30485a')


def footer(a, w, y):
    a.line((34,y,w-34,y),'#30485a')
    a.tx(34,y+29,'示例数据   ·   游戏外静态预览，非 Unity／游戏内渲染',14,GRAY)
    a.tx(w-34,y+29,'Ctrl+O  开关浮窗      Esc  不关闭浮窗',14,ICE,'rm')


def main():
    OUT.mkdir(exist_ok=True)
    a = Sheet(1160,734,'#0e1924')
    heading(a,1160,'常用蓝图','浮窗与格位')
    a.tx(34,113,'默认 5 格',18,WHITE,bold=True)
    a.tx(563,113,'420 × 166',14,GRAY,'rm')
    field(a,34,141,529,207)
    a.put(window(focus=1),88,161)
    a.tx(34,372,'拖动标题栏移动，点图钉置顶。双击蓝图进入粘贴预览。',15,GRAY)
    a.tx(34,426,'点空格选图',18,WHITE,bold=True)
    a.tx(563,426,'蓝图库选中「抽水站」后',14,GRAY,'rm')
    field(a,34,452,529,206)
    a.put(window(picking=True, focus=4),88,453)
    a.tx(597,113,'展开到 20 格',18,WHITE,bold=True)
    a.tx(1126,113,'420 × 412',14,GRAY,'rm')
    field(a,597,141,529,456)
    a.put(window(n=20,focus=12,menu=True),651,162)
    a.tx(597,620,'格间拖动换位。原图找不到时保留格位，右键可重新绑定。',15,GRAY)
    a.tx(597,649,'调小容量只隐藏后面的格子，调大后原位恢复。',15,GRAY)
    footer(a,1160,677)
    a.save('常用蓝图-浮窗与格位')
    b = Sheet(1480,735,'#0e1924')
    heading(b,1480,'布局高度与贴边位置','同一屏幕 1920 × 1080   /   右上角局部')
    for x, w, ui in [(34,546,900),(600,440,1200),(1060,386,1440)]:
        ratio = 1080/ui
        b.tx(x,119,'UI 高度  '+str(ui),18,ICE if ui==1200 else WHITE, bold=True)
        b.tx(x+w,119, f'{round(420*ratio)} × {round(412*ratio)} px',14,GRAY,'rm')
        field(b,x,151,w,510)
        b.put(window(n=20),x+w-420*ratio,151,ratio)
    footer(b,1480,678)
    b.save('常用蓝图-布局高度对照')
    for n in range(2,21):
        w, h = geom(n)
        assert 28+(min(n,5)-1)*74+68 <= w-28
        assert 62+((n-1)//5)*82+76 == h-28
    print('19 capacity layouts; 900 / 1200 / 1440 px reference-height sheets rendered')


if __name__ == '__main__':
    main()
