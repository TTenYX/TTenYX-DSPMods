"""Offline layout sample. The panels use one pixel per UI unit; icons are stand-ins."""
from functools import lru_cache
from pathlib import Path
from PIL import Image, ImageDraw, ImageFont

OUT = Path(__file__).resolve().parents[1] / 'docs' / 'previews' / 'batch-status.png'
W, S = 1000, 2
bg, panel, ink, hint, accent, gap, blue, green = (
    '#0b141f', '#203343', '#edf5f9', '#aabdc9', '#7bd9e7', '#ffb167', '#7ec4ff', '#8ce196')
sample = [('铁矿脉', '#83adde', [(13, 5, 7), (14, 12, 19), (17, 17, 23)]),
          ('铜矿脉', '#e98d63', [(11, 0, 0), (15, 12, 17), (12, 12, 18)]),
          ('煤矿脉', '#96a4af', [(16, 7, 11), (18, 12, 16), (14, 14, 22)])]
rows = sum(len(group)+1 for _, _, group in sample)
total = sum(t for _, _, group in sample for t, _, _ in group)
covered = sum(c for _, _, group in sample for _, c, _ in group)
short = sum(t>c for _, _, group in sample for t, c, _ in group)
height = 56 + 131 + 26 + rows*24 + 8 + 80
top, left = 95, 41
canvas = Image.new('RGB', (W*S, (top+height+388)*S), bg)
d = ImageDraw.Draw(canvas)

@lru_cache(None)
def font(n, b=False):
    return ImageFont.truetype('C:/Windows/Fonts/msyh'+('bd' if b else '')+'.ttc', n*S)

def text(x, y, s, n=13, color=ink, anchor='lm', bold=False):
    d.text((round(x*S), round(y*S)), str(s), fill=color, font=font(n,bold), anchor=anchor)

def box(x, y, w, h, color, line=None):
    d.rectangle((int(x*S), int(y*S), int((x+w)*S)-1, int((y+h)*S)-1), fill=color, outline=line, width=S)

def button(x, y, w, h, title, color='#385064', fg=ink, n=13):
    box(x, y, w, h, color)
    text(x+w/2, y+h/2-1, title, n, fg, 'mm')

def ore(cx, cy, color, r=8):
    points = [(-.9,.3),(-.35,-.75),(.45,-.95),(.92,.2),(.45,.83),(-.54,.72)]
    pts=[((cx+x*r)*S,(cy+y*r)*S) for x,y in points]
    d.polygon(pts,fill=color)
    d.polygon([pts[0],pts[4],pts[5],(cx*S,cy*S)],fill='#42596c')
    d.line([pts[1],(cx*S,cy*S),pts[2]],fill='#e0e8ec',width=S)

def footer(y, mode, status, stop='', ratio=None):
    x=left+24
    text(x, y+10, mode, 13, hint)
    for k, line in enumerate(status.split('\n')):
        text(x, y+34+18*k, line, 13, ink)
    if stop: button(x+760, y+26, 110, 24, stop, '#426475')
    if ratio is not None:
        box(x,y+66,750,3,'#12212e')
        box(x,y+66,int(750*ratio),3,accent)

text(41, 32, 'AutoMiner  /  行星批量采矿', 23, ink, bold=True)
text(41, 66, '静态预览 · 非 Unity／游戏内渲染   |   示例数据，图标为示意   |   918 × %d，12 行，1:1' % height, 13, hint)
box(left,top,918,height,panel,'#456375')
box(left,top,918,52,'#253e50')
box(left,top,3,52,accent)
text(left+34,top+32,'行星批量采矿',17,ink,bold=True)
def symbol(cx,cy,s,n):
    d.text((cx*S,cy*S),s,fill=ink,font=ImageFont.truetype('C:/Windows/Fonts/seguisym.ttf',n*S),anchor='mm')
symbol(left+162,top+32,'⚙',20)
text(left+193,top+32,'◇',17,hint,'mm')
text(left+883,top+31,'×',21,accent,'mm')
x,y=left+24,top+56
text(x,y+11,'Giausar III',16,ink)
box(x,y+28,870,36,'#111e2b')
for i,n in enumerate(('大','油','轨')):
    button(x+5+34*i,y+32,28,28,n,'#aa6e40' if not i else '#2a3b4c',ink if not i else hint)
for l,w,s in [(115,92,'批量铺设'),(221,28,'小'),(253,152,'密铺当前采矿机'),(413,92,'补齐电网'),(692,176,'自动前往待建造矿机：关')]:
    button(x+l,y+32,w,28,s,'#35424d',hint if l<692 else ink)
button(x,y+70,45,28,'ALL')
for i, color in enumerate(['#83adde','#e98d63','#5b716b','#667683','#6e797c','#96a4af']+['#425569']*8):
    l=x+55+i*34
    box(l,y+70,28,28,'#a5673c' if i in (0,1,5) else '#192c3b')
    ore(l+14,y+84,color,10)
text(x,y+113,'矿物种类已选择　3/6',13,hint)
text(x+870,y+113,f'已建覆盖 {covered}/{total}　·　未覆盖 {total-covered} 点，涉及 {short} 簇',13,accent,'rm')
y+=131
box(x,y,870,26,'#0c1b27')
text(x+8,y+13,'矿簇',13,hint)
button(x+60,y+3,80,20,'全部折叠')
for label,end in [('矿脉数量',264),('已覆盖矿脉数',364),('未覆盖',444),('等效开采矿脉数',556)]:
    selected=end==444
    text(x+end,y+13,label,12,accent if selected else hint,'rm')
    button(x+end+4,y+4,16,18,'▼' if selected else '','#426979' if selected else '#314657',ink,11)
    if not selected: symbol(x+end+12,y+12,'↕',12)
for label,end in [('复用矿脉数',644),('矿机数量',702),('理论产量 /min',804)]:
    text(x+end,y+13,label,12,hint,'rm')
y+=26
for title,color,group in sample:
    for i,(t,c,b) in enumerate([tuple(map(sum,zip(*group)))]+group):
        box(x,y,856,24,'#162632' if i else '#354e60')
        if not i: button(x+3,y+2,18,20,'▼','#466377',ink,10)
        else:
            text(x+6,y+12,f'#{i:02}',12,hint)
            text(x+837,y+12,'↗',16,ink,'mm')
        ore(x+(54 if i else 34),y+12,color)
        text(x+(68 if i else 48),y+12,title if i else title+f'（{len(group)} 簇）',14,ink)
        for end,v,fg in [(264,t,green if c==t else ink),(364,c,green if c==t else ink),(444,t-c,gap if t>c else hint),
                         (556,b,gap if b>c else ink),(644,b-c,blue if b>c else ink)]:
            text(x+end,y+12,v,14,fg,'rm')
        if c:
            button(x+678,y+2,18,18,'大','#345d86',ink,10)
            text(x+702,y+17,2 if i else sum(2 for _,a,_ in group if a),10,ink,'rm',True)
        v=b*180
        text(x+804,y+12,(f'{v/1000:.2f}'.rstrip('0').rstrip('.')+'K') if v>=1000 else str(v),13,ink,'rm')
        y+=24
footer(y+8,'双机寻优 · 可能重排孤立单台，须确认','正在铺设固体矿 4/9 · 已排 2 · 已有 1 · 受阻 1 · 缺料 0 · 成对 2','停止批量',4/9)
y=top+height+30
for title,mode,status,action,progress in [
    ('电网预估  /  总数未知时不显示百分比','补齐电网 · 只读预估','正在规划覆盖与桥接 · 已选 6 个节点 · 已有待建 3 个（白模 1）','停止补电',None),
    ('电网施工  /  停止后保留已排节点','补齐电网 · 施工中','已处理 5/8 · 绿模 3 · 白模 2 · 失败 0','停止补电',5/8),
    ('施工结果  /  待建不等于已接通','补齐电网 · 本次结果','已排 8/8 · 绿模 6 · 白模 2 · 失败 0 · 预计未覆盖 0 台\n预计合为 1 张网 · 计入原有待建 3 个（白模 1），以建成后为准。','',None)]:
    text(left,y,title,14,accent,bold=True)
    box(left,y+18,918,80,panel)
    footer(y+18,mode,status,action,progress)
    y+=118
OUT.parent.mkdir(exist_ok=True,parents=True)
canvas.resize((W,canvas.height//S),Image.Resampling.LANCZOS).save(OUT)
print(OUT)
