"""Inspector review. Pass a directory containing copies of top/mid/end.png.

The recordings are not shipped. Draw the body once, then crop it at three scroll
positions. Measurements are in UI units, not offsets into the review sheet.
With --live, use only the actual inspector pixels from an accepted capture set.
"""
import argparse
from functools import lru_cache
from hashlib import sha256
import json
from pathlib import Path

from PIL import Image, ImageChops, ImageDraw, ImageFont

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / 'docs/previews'
FONT_DIR = ROOT.parents[1] / '.work/fontcheck/current/sharedassets0'
W, H, TOP, BOTTOM = 394, 657, 30, 55
VIEW = H - TOP - BOTTOM
S = 6
FAC, REC = 390, 490
LOG = 620
BELT = LOG + 26 + 6 * 46 + 10
KEY = BELT + 26 + 3 * 46 + 10
SHARE = KEY + 26 + 13 * 22 + 10 + 26 + 10
HEIGHT = SHARE + 144
INK, LABEL, DIM = '#eff7fc', '#bed0df', '#9fb4c8'
BLUE, CYAN = '#50afff', '#81dbf9'
PANEL, FIELD, SEAM, WELL = '#273447', '#1d2a3c', '#41566d', '#212e40'
FONTS = {'body':'FZZDXJW__1565', 'head':'FZZDXJW__1565', 'thin':'FZXDXJW__1564',
         'num':'SAIRAR__1547', 'semi':'SAIRASB__1578', 'bold':'FZDHTJW__1552'}


def p(*pts):
    return tuple(round(v*S) for v in pts)


@lru_cache(None)
def font(family, sz):
    path = FONT_DIR / (FONTS[family]+'.ttf')
    if not path.is_file():
        path = Path('C:/Windows/Fonts') / ('msyhbd.ttc' if family in ('head','bold') else 'msyh.ttc')
    return ImageFont.truetype(str(path), round(sz*S))


class Layer:
    def __init__(self, w, h, fill=None):
        self.im = Image.new('RGBA',p(w,h),fill)
        self.d = ImageDraw.Draw(self.im)

    def box(self,x,y,w,h,fill):
        a,b,c,d = p(x,y,x+w,y+h)
        self.d.rectangle((a,b,c-1,d-1),fill)

    def polygon(self, pts, col):
        self.d.polygon([p(x,y) for x,y in pts],fill=col)

    def chamfer(self,x,y,w,h,fill,r=3):
        self.polygon([(x,y+r),(x+r,y),(x+w,y),(x+w,y+h-r),(x+w-r,y+h),(x,y+h)],fill)

    def line(self,x,y,xx,yy,colour,width=.66):
        self.d.line(p(x,y,xx,yy),colour,max(1,round(width*S)))

    def text(self,x,y,string,size=13,color=INK,align='l',family='body',limit=None):
        # Vertical ink centre avoids different ascender offsets between Saira and Chinese.
        f=font(family,size)
        x0,y0,x1,y1=f.getbbox(string)
        width=(x1-x0)/S
        if limit is not None:
            assert width<=limit+.5,(string,width,limit)
        left=x-{'l':0,'r':1,'c':.5}[align]*width
        self.d.text((round(left*S-x0),round(y*S-(y0+y1)/2)),string,font=f,fill=color)

    def put(self,im,x,y,w,h):
        self.im.alpha_composite(im.resize(p(w,h),Image.Resampling.LANCZOS),p(x,y))

    def button(self,x,y,w,h,label,fill='#4896d2',fs=13):
        self.chamfer(x,y,w,h,fill,3)
        self.text(x+w/2,y+h/2,label,fs,'#ffffff','c','bold',w-3)

    def field(self,x,y,w,h,s='',family='body',sz=14):
        self.chamfer(x,y,w,h,FIELD,2.5)
        self.line(x,y+h-.3,x+w-3,y+h-.3,SEAM)
        if s: self.text(x+6,y+h/2,s,sz,INK,'l',family,w-9)

    def header(self,y,label,h=26,tip=''):
        self.box(6,y,382,h-2,'#31465e')
        self.box(6,y+h-2,382,.6,'#455971')
        cy=y+(h-2)/2
        self.polygon([(7.2,cy-3.8),(16.8,cy-3.8),(12,cy+4.4)],BLUE)
        self.text(20,cy,label,13,'#f5faff','l','head')
        if tip: self.text(378,cy,tip,12,LABEL,'r')


def extract(img,box):
    """Retain original in-screenshot pixels, replacing just the flat surround."""
    rgb=img.crop(box).convert('RGB')
    ref=Image.new('RGB',rgb.size,rgb.getpixel((0,0)))
    diff=ImageChops.difference(rgb,ref).split()
    alpha=ImageChops.lighter(ImageChops.lighter(diff[0],diff[1]),diff[2])
    alpha=alpha.point(lambda n:max(0,min(255,round((n-2)*12))))
    rgb.putalpha(alpha)
    return rgb


def materials(src):
    shots=[Image.open(src/(n+'.png')).convert('RGB') for n in ('top','mid','end')]
    assert [a.size for a in shots]==[(707,1145),(669,993),(643,1021)]
    top,mid,end=shots
    thumb=top.crop((477,182,623,342)).convert('RGBA')
    marks=[]
    for i in range(20):
        x=96+69*(i%8); y=228+69*(i//8)
        marks.append(extract(end,(x-30,y-30,x+30,y+30)))
    facilities=[extract(top,(89+i*69,862,158+i*69,931)) for i in range(8)]
    # Real second copy of the logistics icons, including the last partial row.
    items=[]
    for i in range(11):
        x=126+276*(i%2); y=140+69*(i//2)
        items.append(extract(mid,(x-30,y-30,x+30,y+30)))
    return thumb,facilities,items,marks


def properties(a,thumb):
    a.text(18,20,'蓝图存放路径',13,LABEL)
    a.text(264,20,'当前路径',12,CYAN,'r')
    a.field(18,30,246,24,'2160 蓝带 - 第四带整格')
    a.text(18,70,'缩略图文字',13,LABEL)
    a.text(194,70,'图标布局',13,LABEL)
    a.field(18,80,170,24,'2160 蓝带 · 整格第 5 轮')
    a.field(194,80,70,24,'2-1','semi')
    a.polygon([(248,90),(256,90),(252,94)],INK)
    a.text(18,120,'作者',13,LABEL)
    a.text(194,120,'版本',13,LABEL)
    a.field(18,130,170,24,'蓝图工坊')
    a.field(194,130,70,24)
    a.put(thumb,278,12,96,106)
    a.button(278,130,96,24,'新建属性')
    a.header(160,'蓝图介绍',28)
    a.button(79,162,80,22,'自动填写…','#52657b',12)
    a.button(278,161,45,24,'复原','#4c9edc')
    a.button(329,161,45,24,'省带','#4c9edc')
    a.field(18,190,358,64)
    for i,t in enumerate(('第四纬度带，三座星际塔，双翼同料共用。普通输送带',
                          '走吸附格，原生物流站接头除外。设计 2160 条/分，需集',
                          '装科技、垂直建造、外接电与持续排氢。未实机试铺。')):
        a.text(24,203+i*19,t,13,'#d8e4ec',limit=347)


def sizing(a,y=264):
    a.header(y,'蓝图大小和锚点')
    for k,(t,v) in enumerate((('宽度','221'),('高度','24'))):
        cy=y+54+k*36
        a.text(18,cy,t,13,LABEL)
        a.field(64,cy-13,120,26,v,'num',15)
    a.box(208,y+36,.7,72,SEAM)
    a.text(230,y+72,'锚点',13,LABEL)
    for i in range(9):
        dx,dy=i%3-1,i//3-1
        cx,cy=330+31*dx,y+72+31*dy
        enabled=i in (0,2,4,6,8)
        col='#f9fbff' if enabled else '#728193'
        a.chamfer(cx-13,cy-13,26,26,'#439bda' if i==8 else '#39536a' if enabled else '#2f3d50',2.8)
        if i==4:
            a.d.ellipse(p(cx-4.1,cy-4.1,cx+4.1,cy+4.1),INK)
        else:
            a.line(cx-dx*4.3,cy-dy*4.3,cx+dx*4.3,cy+dy*4.3,col,1.3)
            a.polygon([(cx+dx*5,cy+dy*5),(cx+dy*2.6,cy-dx*2.6),
                       (cx-dy*2.6,cy+dx*2.6)],col)


def grid(a,y,tiles):
    for i,img in enumerate(tiles):
        x=18+46*(i%8); yy=y+46*(i//8)
        a.box(x+1,yy+1,44,44,WELL)
        a.put(img,x+3,yy+3,40,40)


def components(a,facilities,marks,fac=FAC,rec=REC,grid_top=46):
    a.header(fac,'包含设施',24,'右键点击剔除')
    a.text(86,fac+11,'4216 个设施 / 无上限',12,INK)
    a.button(304,fac+24,64,20,'准备材料',fs=12)
    for i,im in enumerate(facilities):
        x=18+i*46
        a.box(x+1,fac+grid_top+1,44,44,WELL)
        a.put(im,x,fac+grid_top,46,46)
    a.header(rec,'配方',tip='左键点击更改配方')
    grid(a,rec+26,[marks[i] for i in (4,5,7,6,8,9,10,11,12,13,14,16,15)])


def logistics(a,items,top=LOG,limit_size=12,show_limit=False):
    a.header(top,'物流')
    for i,im in enumerate(items):
        x=18+184*(i%2); y=top+26+46*(i//2)
        a.box(x+1,y+1,182,44,WELL)
        a.put(im,x+3,y+3,40,40)
        supply=i in (5,6)
        a.text(x+48,y+13,'本地仓储',12,LABEL)
        a.text(x+48,y+32,'星际供应' if supply else '星际需求',12,
               '#75deb1' if supply else '#ffb47e')
        digits='1000' if i==7 else '20000'
        if show_limit:
            a.text(x+130,y+23,'上限',12,'#c2c5ce','r')
        a.text(x+177,y+23,digits,limit_size,'#f4f7fb','r','num')


def shortcuts(a,title='按键绑定提示',top=KEY):
    rows=[('J','切换蓝图上帝视角'),('Ctrl+T','锁定经度'),('Ctrl+G','锁定纬度'),
          ('Ctrl+B','设定网格捕捉偏移'),('Shift+T','经向镜像'),('Shift+G','纬向镜像'),
          ('Ctrl+Z','撤销'),('Shift+Z','重做'),('F3','切换框选拆除（先进入拆除模式）'),
          ('Ctrl+X','删除蓝图选区内的建筑与植被'),('Alt+A','全选蓝图建筑、装饰物与植被'),
          ('Alt+R','手植 90° 步进（植被/矿脉）'),('Shift+左键','复制装饰/植被保留原大小与朝向')]
    a.header(top,title)
    y=top+26
    for i,(k,t) in enumerate(rows):
        if i in (6,11):
            a.line(18,y+2,376,y+2,SEAM)
            y+=5
        a.chamfer(18,y+2,76,18,'#1b2a3b',2)
        a.box(20,y+19.5,72,.6,'#45607a')
        a.text(56,y+11,k,12 if i==12 else 13,CYAN,'c','body' if i==12 else 'semi',72)
        a.text(106,y+11,t,13,INK,limit=268)
        y+=22
    a.text(18,y+16,'以上快捷键可在 DSPCore 按键页重绑。',12,DIM)
    share=y+36
    assert share-top==SHARE-KEY
    a.box(6,share-6,382,32,WELL)
    a.text(18,share+10,'代码分享',13)
    a.text(106,share+10,'50,711 字节',12,LABEL)
    a.button(199,share,36,20,'复制',fs=12)
    a.button(246,share,37,20,'粘贴',fs=12)
    a.button(292,share,76,20,'仅粘贴设施',fs=12)


def view(body,scroll):
    a=Layer(W,H,PANEL)
    a.im.alpha_composite(body.im.crop(p(0,scroll,W,scroll+VIEW)),p(0,TOP))
    a.box(391,TOP,2,VIEW,'#344459')
    a.box(391,TOP+VIEW*scroll/HEIGHT,2,VIEW**2/HEIGHT,'#5ca6c7')
    a.box(6,H-BOTTOM,382,.8,SEAM)
    a.button(184,H-50,90,30,'删除蓝图','#cf485c',14)
    a.button(284,H-50,90,30,'保存更改','#4896d2',14)
    a.polygon([(0,0),(8,0),(0,8)],'#101c2c')
    return a.im.resize((591,986),Image.Resampling.LANCZOS)


def preview_views(src):
    thumb,facilities,items,marks=materials(src)
    body=Layer(W,HEIGHT)
    properties(body,thumb)
    sizing(body)
    components(body,facilities,marks)
    logistics(body,items)
    body.header(BELT,'传送带标记')
    grid(body,BELT+26,marks)
    shortcuts(body)
    positions=(0,LOG-16,BELT-6)
    assert positions[1]+VIEW==KEY+26+2*22
    assert positions[2]+VIEW>=SHARE+26
    return [view(body,v) for v in positions]


def live_views(src):
    info=json.loads((src/'run-info.json').read_text(encoding='utf-8-sig'))
    if not info['accepted'] or not info['saves_unchanged'] or info['probe_remaining']:
        raise ValueError('Review a completed, accepted inspector run only')
    views=[]; size=None
    for tag in ('top','logistics','keys'):
        name=f'blueprint-browser-layout-{tag}.png'
        shot=src/name
        if sha256(shot.read_bytes()).hexdigest()!=info['quick_shots'][name]:
            raise ValueError(f'Capture mismatch: {name}')
        with Image.open(shot) as im:
            if im.size not in ((1600,900),(3200,1800)):
                raise ValueError(f'Expected a 1600x900 or 3200x1800 screenshot, got {im.size}')
            scale=im.width/1600
            size=im.size
            crop=im.crop(tuple(round(v*scale) for v in (990,179,1286,672))).convert('RGBA')
            views.append(crop.resize((592,986), Image.Resampling.LANCZOS))
    return views,info['build'],size


def render(src,live):
    if live:
        views,build,size=live_views(src)
        title=f'隔离实机   /   构建 {build}   ·   示例蓝图'
        footer=f'同一检查器的三个滚动位置    /    取自 {size[0]} × {size[1]} 整屏截图    /    按同一尺寸展示'
    else:
        views=preview_views(src)
        title='静态预览   /   非 Unity 渲染   ·   截图与示例数据'
        footer='同一检查器的三个滚动位置    /    394 × 657 UI    /    1.5 倍显示'
    board=Image.new('RGB',(1884,1150),'#101c2c')
    d=ImageDraw.Draw(board)
    def tx(x,y,text,sz,col,kind='body',anc='lm'):
        ff=font(kind,sz/S)
        d.text((x,y),text,font=ff,fill=col,anchor=anc)
    tx(32,40,'蓝图检查器',32,INK,'bold')
    tx(224,42,'BlueprintPlus',24,'#8daac4','semi')
    tx(1853,40,title,18,LABEL,anc='rm')
    for i,(img,name) in enumerate(zip(views,('蓝图信息与设施','物流与传送带标记','按键绑定与代码分享'))):
        x=31+i*616
        d.line((x,77,x+590,77),fill='#364c63',width=1)
        d.line((x,77,x+36,77),fill=BLUE,width=2)
        tx(x,100,name,19,'#c4d9eb')
        board.paste(img,(x,122),img)
    tx(32,1129,footer,16,DIM)
    OUT.mkdir(parents=True,exist_ok=True)
    path=OUT/('检查器-分区与排版-实机.png' if live else '检查器-分区与排版-预览.png')
    board.save(path)
    print(path,board.size)


if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('source',type=Path)
    parser.add_argument('--live',action='store_true',help='use a verified InspectorFooter output directory')
    args=parser.parse_args()
    render(args.source,args.live)
