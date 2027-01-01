"""Render the Ctrl+H window mockups. Test images only; no Unity or game I/O."""
from pathlib import Path
from functools import lru_cache
from PIL import Image, ImageDraw, ImageFont

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / 'docs' / 'previews'
ICONS = ROOT / 'tools' / 'batch-settings-preview-icons'
FONTS = Path('C:/Windows/Fonts')
WINDOW_W, WINDOW_H = 960, 620
BG, PAPER, HEADER = '#121922', '#2b343e', '#333e4a'
EDGE, SEAM, INSET = '#52697c', '#43515f', '#212b35'
TEXT, MUTED, SUBTLE = '#e6edf3', '#b7c6d2', '#94aabd'
CYAN, WARM, GREEN = '#a7d9f3', '#ffc987', '#afe0b5'
ACTIVE, BUTTON, GOLD = '#354e61', '#26343f', '#6b543d'


@lru_cache(maxsize=48)
def font(size, bold=False):
    return ImageFont.truetype(str(FONTS / ('Dengb.ttf' if bold else 'Deng.ttf')), size)


class Art:
    def __init__(self, size):
        self.image = Image.new('RGB', size, BG)
        self.d = ImageDraw.Draw(self.image)

    def text(self, xy, value, size=17, color=TEXT, bold=False, anchor=None, maxw=None):
        f = font(size, bold)
        if maxw is not None and self.d.textlength(value, font=f) > maxw:
            raise ValueError(f'text overflow ({maxw} px): {value}')
        self.d.text(xy, value, font=f, fill=color, anchor=anchor)

    def rect(self, box, fill, line=None):
        self.d.rectangle(box, fill=fill, outline=line)

    def line(self, coords, color=SEAM, width=1):
        self.d.line(coords, fill=color, width=width)

    def frame(self, x, y, w, h, fill=PAPER, outline=EDGE):
        # Beveled corners and a short shadow use the same shape as the window.
        def contour(dx, dy):
            l, t, r, b = x + dx, y + dy, x + w + dx, y + h + dy
            return [(l + 7, t), (r - 7, t), (r, t + 7), (r, b - 7),
                    (r - 7, b), (l + 7, b), (l, b - 7), (l, t + 7)]
        self.d.polygon(contour(0, 8), fill='#0b1118')
        self.d.polygon(contour(0, 0), fill=fill, outline=outline)

    def button(self, x, y, w, label, kind='normal', height=33):
        fill, edge, ink = {'normal': (BUTTON, EDGE, TEXT), 'active': (ACTIVE, '#7197ad', '#e6f7ff'),
                           'confirm': (GOLD, WARM, '#fff0d7'), 'dim': (INSET, SEAM, SUBTLE)}[kind]
        self.rect((x, y, x+w, y+height), fill, edge)
        self.text((x+w/2, y+height/2 + 1), label, 15, ink, anchor='mm', maxw=w-10)

    def check(self, x, y, active, size=20):
        self.rect((x, y, x+size, y+size), ACTIVE if active else INSET, EDGE)
        if active:
            self.line([(x+4, y+10), (x+8, y+15), (x+16, y+5)], '#e8f7ff', 2)

    def tag(self, x, y, text, width, ink=CYAN, fill=INSET):
        self.rect((x, y, x+width, y+25), fill, EDGE)
        self.text((x+width/2, y+12), text, 14, ink, anchor='mm', maxw=width-8)

    def heading(self, title, width):
        self.text((32, 23), title, 34, bold=True, maxw=width-250)
        self.text((33, 66), '游戏外静态预览 · 非 Unity／游戏内渲染 · 示例数据', 17, SUBTLE)
        self.text((width-32, 42), 'BlueprintPlus  /  设计审阅', 17, MUTED, anchor='rm')
        self.line((32, 100, width-32, 100), SEAM)


def category_row(a, x, y, symbol, label, count, selected):
    a.rect((x, y, x+185, y+39), ACTIVE if selected else INSET, EDGE if selected else SEAM)
    if selected:
        a.rect((x, y, x+3, y+39), '#89c5e7')
    a.rect((x+9, y+8, x+32, y+31), '#455d6e' if selected else '#354655')
    a.text((x+20, y+20), symbol, 13, CYAN, anchor='mm')
    a.text((x+43, y+10), label, 16, TEXT if selected else MUTED, bold=selected, maxw=108)
    a.text((x+174, y+20), count, 15, CYAN if selected else SUBTLE, anchor='rm')


@lru_cache(maxsize=8)
def item_icon(name, size):
    with Image.open(ICONS / f'item_{name}.png') as source:
        icon = source.convert('RGBA')
    icon.thumbnail((size, size), Image.Resampling.LANCZOS)
    return icon


def model_icon(a, x, y, name, count, selected):
    a.rect((x, y, x+53, y+36), ACTIVE if selected else INSET, '#8ab6ce' if selected else EDGE)
    icon = item_icon(name, 32)
    a.image.paste(icon, (x+2+(32-icon.width)//2, y+2+(32-icon.height)//2), icon)
    a.text((x+50, y+32), str(count), 13, TEXT if selected else MUTED, bold=True, anchor='rb')


def window(a, x, y, mode):
    a.frame(x, y, WINDOW_W, WINDOW_H)
    a.rect((x+1, y+8, x+WINDOW_W-1, y+50), HEADER)
    a.text((x+22, y+13), '蓝图选区批量设置', 24, bold=True)
    a.tag(x+800, y+14, 'Ctrl+H', 74)
    a.line((x+914, y+19, x+932, y+37), TEXT, 2)
    a.line((x+932, y+19, x+914, y+37), TEXT, 2)

    a.text((x+23, y+66), '现场已选 28', 20, bold=True)
    for dx, name, color in [(143, '已建 21', TEXT), (225, '白模 3', CYAN), (307, '绿模 4', GREEN)]:
        a.tag(x+dx, y+65, name, 72, color)
    a.text((x+930, y+78), '蓝图复制模式  ·  仅设置现场建筑', 15, MUTED, anchor='rm')
    a.line((x+22, y+106, x+938, y+106))
    a.line((x+224, y+121, x+224, y+535))

    a.text((x+22, y+123), '设施分类', 17, CYAN, bold=True)
    for row, (sym, label, count, key) in enumerate([
        ('研', '生产与研究', '10', 'lab'), ('运', '物流与配送', '12', 'station'),
        ('防', '防御设施', '6', 'turret'), ('仓', '容器与传送', '—', ''),
        ('能', '能源与戴森', '—', ''), ('标', '监测与标记', '—', ''),
    ]):
        category_row(a, x+22, y+153+row*44, sym, label, count, mode == key and key != '')
    a.line((x+22, y+428, x+207, y+428))
    category_row(a, x+22, y+440, '沙', '沙盒专用', '—', False)
    a.text((x+24, y+491), '仅在沙盒工具开启时可编辑', 13, SUBTLE, maxw=181)

    r = x+245
    if mode == 'lab':
        title, models, tabs = '矩阵研究站', [('lab', 10, True)], []
        selected, scope = '已选 10 层  ·  已建 6 / 白模 2 / 绿模 2', '配方／模式／增产联动同一座研究站的整叠'
        rows = [('工作模式', '矩阵生产', '不修改', False), ('生产配方', '混合值', '电磁矩阵', True),
                ('增产类型', '混合值', '额外产出', True), ('实体警报', '混合值', '不修改', False)]
        hint1, hint2 = '预计涉及 12 层：选中 10 层 + 同叠联动 2 层', '其他研究站不受影响。预建参数按原生规则在完工时接续。'
        footer = '已勾选 2 项  ·  预计影响 12 层'
    elif mode == 'turret':
        title, models, tabs = '导弹防御塔', [('turret-missile', 4, True), ('turret-gauss', 2, False)], []
        selected, scope = '已选 4 座  ·  已建 3 / 绿模 1', '优先级仅列本型号可设置的攻击层'
        rows = [('防御编组', '混合值', '编组 3', True), ('地面目标', '标准', '优先', True),
                ('太空目标', '混合值', '不修改', False), ('实体警报', '关闭', '开启', True)]
        hint1, hint2 = '预计影响 4 座导弹防御塔', '绿模保存完工设置；不填装弹药，也不触发开火。'
        footer = '已勾选 3 项  ·  预计影响 4 座'
    elif mode == 'station':
        title = '星际物流运输站'
        models, tabs = [('interstellar-logistic-station', 12, True)], [('货槽与供需', True), ('运距与起运量', False), ('端口与配队', False)]
        selected, scope = '已选 12 座  ·  已建 10 / 白模 1 / 绿模 1', '货槽 1  ·  安全退料换货：开启'
        rows = [('货种', '钛块', '钛合金', True), ('容量上限', '5,000', '不修改', False),
                ('本地供需', '本地供应', '本地需求', True), ('星际供需', '混合值', '不修改', False)]
        hint1, hint2 = '预览后确认：先算可改对象、返还货物和跳过原因', '同货种调容量／供需不会清货；未勾选字段不写入。'
        footer = '已勾选 2 项  ·  尚未应用'
    else:
        raise ValueError(mode)

    a.text((r, y+123), '建筑型号', 16, CYAN, bold=True)
    for i, (key, count, active) in enumerate(models):
        model_icon(a, r+85+i*60, y+116, key, count, active)
    a.text((r+308, y+121), title, 18, bold=True)
    a.text((r+308, y+146), selected, 14, MUTED, maxw=380)
    if tabs:
        for i, (tab, active) in enumerate(tabs):
            a.button(r+144*i, y+184, 132, tab, 'active' if active else 'normal', 29)
    else:
        a.text((r, y+188), '悬停图标可查看建筑全名', 14, SUBTLE)
    a.text((r, y+226), scope, 15, CYAN, maxw=680)

    a.rect((r, y+255, x+934, y+281), HEADER)
    for xx, label in [(8, '改'), (42, '设置项'), (247, '当前值'), (411, '新值')]:
        a.text((r+xx, y+260), label, 14, MUTED)
    for i, (name, current, draft, checked) in enumerate(rows):
        top = y+282+i*39
        a.rect((r, top, x+934, top+38), '#27333e' if i%2==0 else INSET)
        a.check(r+7, top+9, checked)
        a.text((r+42, top+10), name, 16, maxw=195)
        a.text((r+247, top+10), current, 16, MUTED, maxw=150)
        a.button(r+409, top+5, 239, draft + ('   ▾' if checked else ''), 'active' if checked else 'dim', 28)
    a.rect((x+925, y+282, x+933, y+437), '#16212b')
    a.rect((x+927, y+289, x+932, y+361), '#6b8294')
    a.text((r, y+454), hint1, 16, WARM if mode=='lab' else CYAN, bold=True, maxw=683)
    a.text((r, y+480), hint2, 14, MUTED, maxw=684)

    a.line((x+22, y+544, x+938, y+544))
    a.text((x+22, y+565), footer, 18, CYAN, bold=True)
    a.text((x+22, y+591), '只改勾选项；预览与取消不写入。', 14, MUTED)
    a.button(x+695, y+566, 93, '取消')
    a.button(x+800, y+566, 136, '预览应用', 'active')


def confirm(a, x, y):
    w = 550
    a.frame(x, y, w, 327, '#28323d')
    a.text((x+20, y+14), '应用物流塔设置？', 24, bold=True)
    a.text((x+20, y+53), '货槽 1  ·  钛块 → 钛合金', 17)
    a.tag(x+20, y+88, '可应用 8 座', 113, GREEN, '#2e433e')
    a.tag(x+142, y+88, '跳过 4 座', 113, WARM, '#4b3c32')
    a.text((x+20, y+130), '3 座有在途订单  ·  1 座退料空间不足', 16, WARM)
    a.text((x+20, y+167), '预计安全退回：钛块 × 240', 17)
    a.text((x+20, y+194), '2 个出货口将随货槽改为发送钛合金', 15, MUTED)
    a.text((x+20, y+224), 'Ctrl+Z 可撤销配置；不撤回已退货物或订单。', 15, MUTED, maxw=w-40)
    a.line((x+20, y+255, x+w-20, y+255))
    a.button(x+262, y+271, 100, '返回')
    a.button(x+374, y+271, 156, '应用可改的 8 座', 'confirm')


def settings(a, x, y):
    w = 550
    a.frame(x, y, w, 222)
    a.text((x+20, y+16), 'BlueprintPlus 设置', 21, bold=True)
    for dy, title, body in [
        (57, '启用选区批量设置', '默认开启；蓝图复制模式中 Ctrl+H 打开面板。'),
        (123, '安全退料换货', '默认开启；关闭后在途订单不再拦截，仍核验退料。'),
    ]:
        a.check(x+20, y+dy, True, 22)
        a.text((x+52, y+dy), title, 18)
        a.text((x+52, y+dy+28), body, 15, MUTED, maxw=w-76)


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    a = Art((2048, 804))
    a.heading('蓝图选区批量设置', 2048)
    a.text((32, 118), '01  生产与研究', 18, CYAN, bold=True)
    a.text((1055, 118), '02  防御设施', 18, CYAN, bold=True)
    window(a, 32, 151, 'lab')
    window(a, 1055, 151, 'turret')
    a.image.save(OUT/'蓝图选区批量设置-生产与防御.png', optimize=True)

    b = Art((1620, 804))
    b.heading('物流塔换货与应用确认', 1620)
    b.text((32, 118), '03  物流塔货槽', 18, CYAN, bold=True)
    b.text((1035, 118), '04  应用前复核', 18, CYAN, bold=True)
    window(b, 32, 151, 'station')
    confirm(b, 1035, 151)
    b.text((1035, 510), '05  默认开关', 18, CYAN, bold=True)
    settings(b, 1035, 546)
    b.image.save(OUT/'蓝图选区批量设置-物流与应用.png', optimize=True)


if __name__ == '__main__':
    main()
