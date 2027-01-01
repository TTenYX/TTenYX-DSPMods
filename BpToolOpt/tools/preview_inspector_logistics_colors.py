"""Static review plate for the inspector logistics text colours; no game I/O.

Native station colours come from the serialized UIStationStorage prefab fields:
supplyColor #3C8BA6, demandColor #E08C5E, noneSpColor #B2B2B2.
"""
from pathlib import Path

from PIL import Image

from preview_quick_blueprints import OUT, Sheet, p

ART = Path(__file__).resolve().parent / 'batch-settings-preview-icons'
BG, PANEL, NATIVE = '#10161e', '#434355', '#2d3342'
INK, DIM, SEAM, ICE = '#eaf3f9', '#a8b4c2', '#3a4053', '#79d6ff'

OLD = {'supply': '#75DEB1', 'demand': '#FFB47E', 'none': '#E1E1E4'}
NEW = {'supply': '#3C8BA6', 'demand': '#E08C5E', 'none': '#B2B2B2'}
BASE = {'supply': '#3C8BA6', 'demand': '#E08C5E', 'none': '#B2B2B2'}
CHIP = {'supply': '本地供应', 'demand': '星际需求', 'none': '星际仓储'}

TILES = [
    [('oil-extractor', '本地供应', 'supply', '星际需求', 'demand', '500'),
     ('oil-refinery', '本地需求', 'demand', '星际供应', 'supply', '1000')],
    [('chemical-plant', '本地仓储', 'none', '星际仓储', 'none', '20000'),
     ('water-pump', '供应', 'supply', None, None, '100')],
]


def icon(name, size=40):
    with Image.open(ART / f'item_{name}.png') as img:
        return img.convert('RGBA').resize(p(size, size), Image.Resampling.LANCZOS)


def inspector(palette, *, old=False, caption=''):
    a = Sheet(394, 280, PANEL)
    a.poly((14, 20, 24, 20, 19, 27), ICE)
    a.tx(28, 23, '物流', 13, INK)
    if caption:
        a.tx(376, 23, caption, 11, DIM, 'rm')
    a.line((14, 36, 380, 36), SEAM, 1)
    for row, cells in enumerate(TILES):
        for col, (art, local, lk, remote, rk, limit) in enumerate(cells):
            x, y = 18 + col * 184, 48 + row * 58
            a.im.alpha_composite(icon(art), p(x + 3, y + 3))
            a.tx(x + 48, y + (12 if remote else 22), local, 12, palette[lk])
            if remote:
                a.tx(x + 48, y + 31, remote, 12, palette[rk])
            a.tx(x + 130, y + 22, '上限', 12, '#c2c5ce', 'rm')
            a.tx(x + 177, y + 22, limit, 12, '#f4f7fb', 'rm')
    return a


def native_panel():
    a = Sheet(394, 280, NATIVE)
    a.tx(18, 22, '原版物流站 · 模式底色', 13, INK)
    a.tx(376, 22, 'UIStationStorage', 11, DIM, 'rm')
    a.line((18, 38, 376, 38), '#41495c', 1)
    for i, key in enumerate(('supply', 'demand', 'none')):
        y = 58 + i * 58
        a.tx(18, y + 14, {'supply': '供应', 'demand': '需求', 'none': '仓储'}[key], 12, DIM)
        a.box(92, y, 132, 28, BASE[key], '#ffffff22')
        a.tx(158, y + 14, CHIP[key], 12, '#ffffff', 'mm')
        a.tx(374, y + 14, BASE[key], 12, INK, 'rm')
    a.tx(18, 242, '白字 + 模式底色；底色取自预制体序列化字段', 11, DIM, limit=360)
    a.tx(18, 262, 'supplyColor / demandColor / noneSpColor', 11, DIM, limit=360)
    return a


def swatch_row(a, x, y, label, base):
    a.tx(x, y, label, 13, DIM)
    a.box(x + 46, y - 10, 16, 20, base)
    a.tx(x + 70, y, base, 13, INK)
    a.tx(x + 146, y, '原版底色 = 文字色', 13, DIM)


def board():
    a = Sheet(1360, 790, BG)
    a.tx(36, 42, '蓝图检查器 · 物流模式文字颜色', 26, INK)
    a.tx(1324, 44, '静态预览  /  示例数据', 14, DIM, 'rm')
    a.line((36, 76, 1324, 76), '#2f3a48', 1)
    a.tx(36, 102, '直接使用游戏原版物流站的三色模式底色，作为检查器物流模式的文字色。', 15, INK, limit=1280)

    a.tx(36, 138, '修改前', 16, INK)
    a.tx(467, 138, '修改后（使用原版底色）', 16, INK)
    a.tx(898, 138, '原版底色参考', 16, INK)
    a.put(inspector(OLD, old=True), 36, 154)
    a.put(inspector(NEW), 467, 154)
    a.put(native_panel(), 898, 154)

    a.tx(36, 458, '本地供应 #75DEB1  ·  星际需求 #FFB47E', 13, DIM)
    a.tx(36, 482, '仓储沿用白色说明文字', 13, DIM)
    a.tx(467, 458, '本地供应 #3C8BA6  ·  星际需求 #E08C5E', 13, DIM)
    a.tx(467, 482, '仓储（本地 / 星际） #B2B2B2', 13, DIM)
    a.tx(898, 458, '供应 #3C8BA6  ·  需求 #E08C5E  ·  仓储 #B2B2B2', 13, DIM, limit=400)
    a.tx(898, 482, '原版物流站按钮底色，文字色与之一致', 13, DIM)

    a.line((36, 516, 1324, 516), '#2f3a48', 1)
    a.tx(36, 545, '口径', 16, INK)
    swatch_row(a, 36, 582, '供应', BASE['supply'])
    swatch_row(a, 36, 618, '需求', BASE['demand'])
    swatch_row(a, 36, 654, '仓储', BASE['none'])
    a.tx(380, 582, '本地供应 / 供应 / 星际供应', 13, DIM)
    a.tx(380, 618, '本地需求 / 需求 / 星际需求', 13, DIM)
    a.tx(380, 654, '本地仓储 / 仓储 / 星际仓储', 13, DIM)
    a.tx(760, 560, '深色面板对比度（#434355 底）', 14, INK)
    a.tx(760, 588, '供应 2.8  ·  需求 4.2  ·  仓储 4.6', 13, DIM)
    a.tx(760, 622, '按你的选择直接使用原版底色，不再额外提亮。', 14, INK)
    a.tx(760, 654, '只改检查器「物流」区的模式文字；', 13, DIM)
    a.tx(760, 678, '上限数字、说明文字、图标、布局与点击行为都不变。', 13, DIM)

    a.line((36, 720, 1324, 720), '#2f3a48', 1)
    a.tx(36, 744, '游戏外静态预览 · 非 Unity／游戏内渲染 · 底色取自游戏 UIStationStorage 预制体', 13, DIM)
    a.tx(1324, 744, '尺寸为游戏 UI 单位', 13, DIM, 'rm')
    a.save('检查器-物流模式文字颜色-预览')


if __name__ == '__main__':
    OUT.mkdir(exist_ok=True, parents=True)
    board()
