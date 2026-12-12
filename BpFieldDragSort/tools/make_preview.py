"""Static PNG preview of the drag-sort UI change (NOT an in-game render). Dev tool only."""
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / "tools" / "ui-preview.png"
S = 2
W, H = 560 * S, 470 * S

PANEL = (44, 49, 62, 255)
ROW_BG = (56, 63, 80, 255)
ROW_BORDER = (96, 112, 138, 255)
TEXT = (222, 228, 236, 255)
MUTED = (150, 160, 175, 255)
HANDLE = (225, 232, 240, 255)
ACCENT = (77, 184, 255, 255)


def font(size):
    for cand in ("msyh.ttc", "msyhbd.ttc", "simhei.ttf"):
        try:
            return ImageFont.truetype(cand, size)
        except OSError:
            continue
    return ImageFont.load_default()


def main():
    f_title = font(20)
    f_label = font(15)
    f_muted = font(13)
    f_note = font(14)

    img = Image.new("RGBA", (W, H), (30, 34, 44, 255))
    d = ImageDraw.Draw(img)
    d.rounded_rectangle([8 * S, 8 * S, (W - 8) * S, (H - 8) * S], radius=10 * S, fill=PANEL)
    d.text((26 * S, 20 * S), "属性", font=f_title, fill=TEXT)
    d.text((W - 200 * S, 22 * S), "拖动 ≡ 调整顺序", font=f_label, fill=ACCENT)

    x, w, h, pitch = 26, 508, 72, 88
    rows = [
        ("属性 1", "微型粒子对撞机 · 原矿 30/min", "normal"),
        ("属性 2", "2160 蓝带 · 整格第 5 轮", "normal"),
        ("属性 3", "8400x8", "dragging"),
        ("属性 4", "全流程蓝图包 vi1.9", "normal"),
    ]
    gap_y = None
    drag_dy = 0
    ys = []
    for i, (_, _, state) in enumerate(rows):
        yy = 64 + i * pitch
        if state == "dragging":
            drag_dy = -10
            ys.append(yy + drag_dy)
        else:
            ys.append(yy)
    # insertion gap between row 0 and row 1 (target slot 1)
    gap_y = ys[0] + h + (pitch - h) // 2

    def draw_row(i, dy=0):
        name, value, state = rows[i]
        yy = ys[i] + dy
        if state == "dragging":
            fill, border = (52, 96, 150, 255), ACCENT
        else:
            fill, border = ROW_BG, ROW_BORDER
        d.rounded_rectangle([x * S, yy * S, (x + w) * S, (yy + h) * S], radius=6 * S,
                            fill=fill, outline=border, width=2 * S)
        d.text(((x + 14) * S, (yy + 12) * S), name, font=f_label, fill=TEXT)
        d.text(((x + 14) * S, (yy + 38) * S), value, font=f_muted, fill=MUTED)
        # vanilla buttons: delete × + icon picker, untouched, at their native spot
        d.text(((x + w - 92) * S, (yy + h // 2 - 9) * S), "×", font=f_label, fill=MUTED)
        bx = (x + w - 72) * S
        d.rounded_rectangle([bx * S, (yy + h // 2 - 8) * S, (bx + 16) * S, (yy + h // 2 + 8) * S],
                            radius=3 * S, outline=MUTED, width=S)
        d.line([(bx + 4) * S, (yy + h // 2) * S, (bx + 12) * S, (yy + h // 2) * S], fill=MUTED, width=S)
        d.line([(bx + 8) * S, (yy + h // 2 - 4) * S, (bx + 8) * S, (yy + h // 2 + 4) * S], fill=MUTED, width=S)
        # drag zone: the whole empty block between the buttons and the panel edge
        zx0, zx1 = (x + w - 58) * S, (x + w - 8) * S
        d.rounded_rectangle([zx0, (yy + 8) * S, zx1, (yy + h - 8) * S],
                            radius=4 * S, fill=(30, 34, 44, 220))
        for k in (-7, 0, 7):
            d.rounded_rectangle([(zx0 + zx1) // 2 - 9 * S, (yy + h // 2 + k - 2) * S,
                                 (zx0 + zx1) // 2 + 9 * S, (yy + h // 2 + k + 2) * S],
                                radius=2 * S, fill=HANDLE)

    # gap highlight under everything
    d.rounded_rectangle([x * S, (gap_y - 5) * S, (x + w) * S, (gap_y + 5) * S], radius=4 * S,
                        fill=(77, 184, 255, 120))
    draw_row(0)
    draw_row(2, drag_dy)
    draw_row(1)
    draw_row(3)

    d.text((26 * S, (H - 40) * S),
           "静态预览：非 Unity／游戏内渲染。示意：≡ 常驻手柄（行右端）＋ 拖动让位 ＋ 蓝色插入位",
           font=f_note, fill=MUTED)
    img = img.resize((W // S, H // S), Image.LANCZOS)
    img.save(OUT)
    print(OUT)


if __name__ == "__main__":
    main()
