"""Visual review only: composite the inspector over the supplied scene.

Use the same top/mid/end.png copies as preview_inspector_layout.py.
No opaque replacement for the inspector or any of its standard input fields.
"""
import argparse
from pathlib import Path

from PIL import Image, ImageDraw, ImageFilter

import preview_inspector_layout as ui


class Native(ui.Layer):
    def box(self,x,y,w,h,fill):
        if fill == ui.WELL or fill == '#45607a':
            return  # no persistent cell trays or dark share bar
        super().box(x,y,w,h,fill)

    def chamfer(self,x,y,w,h,fill,r=3):
        # Resting keys are text, not another set of clickable buttons.
        if fill == '#1b2a3b':
            return
        fill={'#52657b':'#88898d','#2f3d50':(255,255,255,9),
              '#39536a':(107,173,199,36),'#439bda':(70,171,242,220)}.get(fill,fill)
        super().chamfer(x,y,w,h,fill,r)

    def field(self,x,y,w,h,s='',family='body',sz=14):
        self.chamfer(x,y,w,h,(143,210,255,11),2.5)
        if s:
            self.text(x+6,y+h/2,s,sz,'#ccd0dc','l',family,w-9)

    def header(self,y,label,h=26,tip=''):
        cy=y+h/2
        self.polygon([(7.2,cy-3.8),(16.8,cy-3.8),(12,cy+4.4)],ui.BLUE)
        self.text(20,cy,label,13,'#f6f7fb','l','head')
        if tip:
            self.text(378,cy,tip,12,'#c1c2ce','r')
        if y != 160:
            self.line(14,y-5,380,y-5,(167,233,255,20))

    def text(self,x,y,string,size=13,color=ui.INK,align='l',family='body',limit=None):
        color={ui.LABEL:'#e0e2ea',ui.INK:'#efeff4',ui.CYAN:'#6dd7eb',ui.DIM:'#c3c4ce',
               '#728193':'#898a97','#d8e4ec':'#ccced8'}.get(color,color)
        if string=='当前路径': color='#f6f7fc'
        super().text(x,y,string,size,color,align,family,limit)

    def line(self,x,y,xx,yy,colour,width=.66):
        super().line(x,y,xx,yy,(167,233,255,22) if colour==ui.SEAM else colour,width)


def native_views(src,reordered=False,limit_size=16):
    thumb,facilities,items,marks=ui.materials(src)
    if reordered:
        fac=254+10
        rec=fac+44+46+10
        belt=rec+26+2*46+10
        log=belt+26+3*46+10
        size=log+26+6*46+10
        key=size+26+96+10
        offsets=(0,belt-8,key+ui.SHARE-ui.KEY+26-ui.VIEW)
    else:
        fac,rec,belt,log,size=ui.FAC,ui.REC,ui.BELT,ui.LOG,264
        key=ui.KEY
        offsets=(0,ui.LOG-16,ui.BELT-6)
    height=key+ui.HEIGHT-ui.KEY
    body=Native(ui.W,height)
    ui.properties(body,thumb)
    ui.components(body,facilities,marks,fac,rec,44 if reordered else 46)
    body.header(belt,'传送带标记')
    ui.grid(body,belt+26,marks)
    ui.logistics(body,items,log,limit_size if reordered else 12,show_limit=reordered)
    ui.sizing(body,size)
    ui.shortcuts(body,'快捷键说明' if reordered else '按键绑定提示',key)
    # The supplied original panel has flat horizontal scan lines. Take only
    # clear margin pixels, so this preview doesn't hardcode a game world tint.
    source=Image.open(src/'top.png').convert('RGB')
    backdrop=source.crop((68,129,70,1096)).filter(ImageFilter.GaussianBlur(1))
    for offset in offsets:
        panel=Native(ui.W,ui.H)
        panel.im.paste(backdrop.resize(panel.im.size), (0,0))
        window=body.im.crop(ui.p(0,offset,ui.W,offset+ui.VIEW))
        panel.im.alpha_composite(window,ui.p(0,ui.TOP))
        panel.box(391,ui.TOP+ui.VIEW*offset/height,2,ui.VIEW**2/height,'#5ca6c7')
        panel.button(184,ui.H-50,90,30,'删除蓝图','#cf485c',14)
        panel.button(284,ui.H-50,90,30,'保存更改','#4896d2',14)
        panel.polygon([(0,0),(8,0),(0,8)],'#777f9f')
        yield panel.im.resize((591,986),Image.Resampling.LANCZOS)


def main(src,live,reordered,limit_size):
    if live:
        views,build,size=ui.live_views(src)
        title=f'隔离实机   /   构建 {build}   ·   示例蓝图'
        footer=f'同一检查器的三个滚动位置    /    取自 {size[0]} × {size[1]} 整屏截图    /    按同一尺寸展示'
    else:
        views=native_views(src,reordered,limit_size)
        title='静态预览   /   非 Unity 渲染   ·   截图与示例数据'
        footer='同一面板的三个滚动位置    /    取自原截图的透底效果，实际底色随游戏场景变化'
    # The frame is presentation only, outside the inspector bounds.
    board=Image.new('RGB',(1884,1150),'#e5ebf4')
    d=ImageDraw.Draw(board)
    def text(x,y,s,size,c,style='body',anchor='lm'):
        d.text((x,y),s,font=ui.font(style,size/ui.S),fill=c,anchor=anchor)
    text(31,40,'蓝图检查器',32,'#283952','bold')
    text(224,42,'BlueprintPlus',24,'#56718d','semi')
    text(1853,41,title,18,'#506381',anchor='rm')
    captions=('蓝图介绍、包含设施与配方','传送带标记与物流','蓝图大小和锚点、快捷键说明') if reordered else ('蓝图信息与设施','物流与传送带标记','按键绑定与代码分享')
    for i,(im,caption) in enumerate(zip(views,captions)):
        x=31+i*616
        d.line((x,77,x+590,77),fill='#b1bfd0')
        d.line((x,77,x+36,77),fill='#3589d0',width=2)
        text(x,100,caption,19,'#364966')
        board.paste(im,(x,122))
    text(31,1129,footer,16,'#506381')
    stem='检查器-新顺序与上限标签' if reordered else '检查器-透底与分隔'
    target=ui.OUT/(stem+('-实机.png' if live else '-预览.png'))
    board.save(target)
    print(target,board.size)


if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('source',type=Path)
    parser.add_argument('--live',action='store_true',help='use an accepted InspectorFooter output directory')
    parser.add_argument('--reordered',action='store_true',help='show facilities first and size after logistics')
    parser.add_argument('--limit-size',type=int,default=16)
    args=parser.parse_args()
    main(args.source,args.live,args.reordered,args.limit_size)
