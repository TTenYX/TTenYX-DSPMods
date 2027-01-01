"""Static review plate for the inspector shortcut guide with local hotkey fallback.

Layout constants come from src/UI/InspectorLayout.cs, InspectorView.cs and
InspectorView.Panels.cs (UiKit.PlaceTopLeft: y=-cursor means top edge at body_top+cursor).
No game or Unity process is started.
"""
from functools import lru_cache
import math
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / 'docs' / 'previews'

SS = 2          # supersampling factor for anti-aliasing
ZOOM = 1.4      # display zoom relative to game UI units
M = SS * ZOOM   # drawing multiplier per UI unit

BG = '#10161e'
PANEL_BG = '#434355'
PANEL_EDGE = '#5b5e73'
SEAM = '#2f3a48'
INK = '#f4f4f6'      # Color(1,1,1,.94) over #434355
HINT = '#b7b7bc'     # Color(1,1,1,.62)
KEY_INK = '#6fd2e2'  # Color(.42,.85,.92,.95)
DIVIDER = '#4b5061'  # Color32(167,233,255,20) over #434355
ACCENT_TAG = '#ffc977'
BOARD_INK = '#eaf3f9'
BOARD_DIM = '#a8b4c2'

PANEL_W = 382.0
HEADER_H = 26.0
KEY_X, KEY_W, KEY_H = 12.0, 76.0, 18.0
HELP_X, HELP_W = 100.0, 268.0
FOOTER_X, FOOTER_W = 12.0, 358.0


@lru_cache(None)
def font(size, bold=False):
    name = 'msyhbd.ttc' if bold else 'msyh.ttc'
    return ImageFont.truetype('C:/Windows/Fonts/' + name, max(1, round(size * M)))


def wrap_lines(draw, text, size, max_w):
    """Word-aware wrap (spaces preferred) approximating Unity HorizontalWrapMode.Wrap."""
    lines = []
    cur = ''
    for ch in text:
        trial = cur + ch
        if draw.textlength(trial, font=font(size)) <= max_w * M or not cur:
            cur = trial
        else:
            if ' ' in cur and ch != ' ':
                head, _, tail = cur.rpartition(' ')
                if head and draw.textlength(tail + ch, font=font(size)) <= max_w * M:
                    lines.append(head)
                    cur = tail + ch
                    continue
            lines.append(cur.rstrip())
            cur = '' if ch == ' ' else ch
    if cur:
        lines.append(cur.rstrip())
    return lines


# (binding_index_or_None, key_zh, key_en, desc_zh, desc_en, group_gap_before)
ROWS = [
    (0, 'J', 'J', '切换蓝图上帝视角', 'Toggle blueprint god view', False),
    (1, 'Ctrl+T', 'Ctrl+T', '锁定经度', 'Lock longitude', False),
    (2, 'Ctrl+G', 'Ctrl+G', '锁定纬度', 'Lock latitude', False),
    (3, 'Ctrl+B', 'Ctrl+B', '设定网格捕捉偏移', 'Set grid snap offset', False),
    (4, 'Shift+T', 'Shift+T', '经向镜像', 'Mirror along longitude', False),
    (5, 'Shift+G', 'Shift+G', '纬向镜像', 'Mirror along latitude', False),
    (6, 'Ctrl+Z', 'Ctrl+Z', '撤销', 'Undo', True),          # GroupGap(6) -> 分隔线
    (7, 'Shift+Z', 'Shift+Z', '重做', 'Redo', False),
    (8, 'F3', 'F3', '切换框选拆除（先进入拆除模式）', 'Toggle drag remove (enter dismantle mode first)', False),
    (9, 'Ctrl+X', 'Ctrl+X', '删除蓝图选区内的建筑与植被', 'Dismantle selected blueprint buildings & vegetation', False),
    (10, 'Alt+A', 'Alt+A', '全选蓝图建筑、装饰物与植被', 'Select all blueprint buildings, decorations & vegetation', False),
    (12, 'Ctrl+H', 'Ctrl+H', '选区建筑批量设置', 'Batch settings for selection', False),  # 新增
    (11, 'Alt+R', 'Alt+R', '手植 90° 步进（植被/矿脉）', 'Step-rotate hand-planted vegetation/veins by 90°', True),  # GroupGap(12)
    (13, 'Ctrl+O', 'Ctrl+O', '开关快速蓝图库', 'Toggle quick blueprint library', False),  # 新增
    (None, 'Shift+左键', 'Shift+LMB', '复制装饰/植被保留原大小与朝向',
     'Copy decoration/vegetation with original scale & yaw', False),
]

FOOTER_ALL_DSPCORE = ('以上快捷键可在 DSPCore 按键页重绑。', 'Rebind these keys on the DSPCore key page.')
FOOTER_ALL_LOCAL = ('快捷键可在配置文件 Hotkeys 节修改。', 'Edit these keys in the Hotkeys section of the cfg.')
FOOTER_MIXED = ('回退键在 cfg Hotkeys 节改，其余在按键页改。', 'Fallback keys: cfg Hotkeys. Others: key page.')


def measure_rows(draw, english):
    cursor = 0.0
    metrics = []
    for idx, (bidx, kzh, ken, dzh, den, gap) in enumerate(ROWS):
        if gap:
            cursor += 5.0  # GroupGap = 5f
        desc = den if english else dzh
        lines = wrap_lines(draw, desc, 13, HELP_W)
        height = max(22.0, float(math.ceil(len(lines) * 16.0)) + 2.0)
        key_default = ken if english else kzh
        metrics.append((cursor, height, lines, key_default, idx))
        cursor += height
    panel_h = HEADER_H + cursor + 26.0  # HeaderHeight + _keyHintsHeight
    return panel_h, metrics, cursor


def render_panel(draw, ox, oy, *, english, overrides, footer_pair, new_rows_note=True):
    """Draw one 382-wide inspector panel at screen top-left (ox, oy). Returns panel height in UI units."""
    panel_h, metrics, cursor_end = measure_rows(draw, english)

    def px(v):
        return round(v * M)

    def text(x, y, s, size, color, anchor='lm', bold=False, max_w=None):
        f = font(size, bold)
        w_px = draw.textlength(s, font=f)
        if max_w is not None and w_px > max_w * M + 0.5:
            raise AssertionError(f'text overflow: {s!r} width={w_px / M:.1f} > {max_w}')
        draw.text((px(ox + x), px(oy + y)), s, font=f, fill=color, anchor=anchor)
        return w_px / M

    draw.rounded_rectangle(
        [px(ox), px(oy), px(ox + PANEL_W), px(oy + panel_h)],
        radius=px(5), fill=PANEL_BG, outline=PANEL_EDGE, width=max(1, px(0.8)))

    # Fold header (height 26, arrow center x=6, title x=14 size 13)
    cy = oy + HEADER_H * 0.5
    draw.polygon([(px(ox + 3.2), px(cy - 2.0)), (px(ox + 8.8), px(cy - 2.0)), (px(ox + 6.0), px(cy + 2.6))], fill=KEY_INK)
    text(14.0, HEADER_H * 0.5, 'Shortcut guide' if english else '快捷键说明', 13, INK, 'lm')

    body_top = HEADER_H  # relative to panel top (oy)
    new_row_indices = {11, 13}

    cursor = 0.0
    for idx, (bidx, kzh, ken, dzh, den, gap) in enumerate(ROWS):
        _, height, lines, key_default, _ = metrics[idx]
        if gap:
            divider_top = body_top + cursor + 2.0  # relative to panel top
            draw.rectangle([px(ox + 12), px(oy + divider_top), px(ox + 370), px(oy + divider_top + 1.0)], fill=DIVIDER)
            cursor += 5.0
        key_top_rel = cursor + (height - KEY_H) * 0.5
        kc_y = body_top + key_top_rel + KEY_H * 0.5
        key_text = overrides.get(bidx, key_default) if bidx is not None else key_default
        best_fs = 10
        for fs in (13, 12, 11, 10):
            if draw.textlength(key_text, font=font(fs)) <= KEY_W * M:
                best_fs = fs
                break
        kw = text(KEY_X + KEY_W * 0.5, kc_y, key_text, best_fs, KEY_INK, 'mm')
        if kw > KEY_W:
            raise AssertionError(f'key label overflow even at {best_fs}pt: {key_text}')

        line_step = 16.0
        block_h = len(lines) * line_step
        first_cy = body_top + cursor + (height - block_h) * 0.5 + line_step * 0.5
        for li, line_txt in enumerate(lines):
            text(HELP_X, first_cy + li * line_step, line_txt, 13, INK, 'lm')

        if new_rows_note and idx in new_row_indices:
            ax = ox + PANEL_W + 8
            ymid_abs = oy + body_top + cursor + height * 0.5
            draw.line([(px(ox + PANEL_W - 2), px(ymid_abs)), (px(ax), px(ymid_abs))], fill=ACCENT_TAG, width=max(1, px(1.0)))
            tag = '新增行' if not english else 'New row'
            draw.text((px(ax + 4), px(ymid_abs)), tag, font=font(10.5, True), fill=ACCENT_TAG, anchor='lm')

        cursor += height

    # Footer at -cursor - 6 (height 20, MiddleLeft) -> text center at cursor + 6 + 10
    footer_text = footer_pair[1] if english else footer_pair[0]
    text(FOOTER_X, body_top + cursor + 6.0 + 10.0, footer_text, 12, HINT, 'lm', max_w=FOOTER_W)
    assert abs(cursor - cursor_end) < 1e-6
    return panel_h


def main():
    OUT.mkdir(exist_ok=True, parents=True)
    board_w = 1260.0
    margin = 36.0
    col_w = PANEL_W + 78  # includes right gutter for "新增行" annotation
    col_gap = 30.0
    header_block = 112.0
    cap_h = 66.0
    row_gap = 32.0
    footer_block = 76.0

    panels = [
        ('A · DSPCore 全部接管（默认 14 键已注册）',
         '键位标签保持默认；页脚沿用原文案',
         dict(english=False, overrides={}, footer_pair=FOOTER_ALL_DSPCORE)),
        ('B · 无 DSPCore · 全部本地回退（Hotkeys 默认键）',
         '键位标签取自 Hotkeys 当前生效值；页脚指向 cfg',
         dict(english=False, overrides={}, footer_pair=FOOTER_ALL_LOCAL)),
        ('C · 无 DSPCore · 玩家改过 cfg（示例数据，非默认）',
         '示例改动：经度锁 Alt+L、撤销 F5、全选 Ctrl+Shift+A（长组合缩字）、批设 Alt+H；其余默认',
         dict(english=False,
              overrides={1: 'Alt+L', 6: 'F5', 10: 'Ctrl+Shift+A', 12: 'Alt+H'},
              footer_pair=FOOTER_ALL_LOCAL)),
        ('D · English · 部分接管混合（示例数据）',
         '示例：经度锁/撤销/全选/批设由 DSPCore 接管；纬锁改 Alt+G、手植改 F6，其余本地回退默认键',
         dict(english=True,
              overrides={2: 'Alt+G', 11: 'F6'},
              footer_pair=FOOTER_MIXED)),
    ]

    probe_img = Image.new('RGB', (8, 8))
    probe_draw = ImageDraw.Draw(probe_img)
    heights = [measure_rows(probe_draw, kw['english'])[0] for _, _, kw in panels]
    row0_h = max(heights[0], heights[1])
    row1_h = max(heights[2], heights[3])

    y0 = header_block
    y1 = y0 + cap_h + row0_h + row_gap
    board_h = y1 + cap_h + row1_h + footer_block + margin

    img = Image.new('RGB', (round(board_w * M), round(board_h * M)), BG)
    draw = ImageDraw.Draw(img)

    def t(x, y, s, size, color=BOARD_INK, anchor='lm', bold=False):
        draw.text((round(x * M), round(y * M)), s, font=font(size, bold), fill=color, anchor=anchor)

    t(margin, 38, '快捷键说明面板 · 本地回退键位与补全预览', 22, BOARD_INK, 'lm', True)
    t(margin, 74, '补全 Ctrl+H（批设）、Ctrl+O（快速库）两行；键位标签按接管来源显示；页脚随运行环境切换', 14, BOARD_DIM)
    draw.line([(round(margin * M), round(98 * M)), (round((board_w - margin) * M), round(98 * M))],
              fill=SEAM, width=max(1, round(M)))

    for i, (cap, sub, kw) in enumerate(panels):
        col = i % 2
        oy = y0 if i < 2 else y1
        ox = margin + col * (col_w + col_gap)
        t(ox, oy + 14, cap, 14.5, BOARD_INK, 'lm', True)
        sub_lines = wrap_lines(draw, sub, 11.5, col_w - 12)
        for si, sline in enumerate(sub_lines[:2]):
            t(ox, oy + 37 + si * 17, sline, 11.5, BOARD_DIM)
        render_panel(draw, ox, oy + cap_h, **kw)

    fy = board_h - footer_block + 6
    draw.line([(round(margin * M), round((fy - 10) * M)), (round((board_w - margin) * M), round((fy - 10) * M))],
              fill=SEAM, width=max(1, round(M)))
    t(margin, fy + 10, '游戏外静态预览 · 非 Unity／游戏内渲染 · 尺寸为游戏 UI 单位（按 1.4 倍等比展示）', 12, BOARD_DIM)
    t(margin, fy + 32, '面板右侧「新增行 / New row」黄字与引线只是审阅标注，不属于面板 UI；实际行高以 Unity 文本 preferredHeight 测量为准', 11.5, BOARD_DIM)

    out_path = OUT / '快捷键说明-本地回退与补全-预览.png'
    final = img.resize((round(board_w * ZOOM), round(board_h * ZOOM)), Image.Resampling.LANCZOS)
    final.save(out_path)
    print(out_path)
    print(f'final size: {final.size}, panel heights: {heights}')


if __name__ == '__main__':
    main()
