# -*- coding: utf-8 -*-
"""Static (non-Unity) preview: confirmation box shown after a blueprint drag-move succeeds.

Background: user's own 蓝图库 screenshot. The dialog is a mock of the game's
UIMessageBox (title / info icon / message / OK) drawn with PIL.
Run: python -X utf8 -B BlueprintPlus/tools/make_move_confirm_preview.py
"""
from __future__ import annotations

import os
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

ROOT = Path(__file__).resolve().parents[3]
OUT = ROOT / "0.MOD设计目标" / "BlueprintPlus" / "preview" / "BlueprintPlus-蓝图移动确认框预览.png"
BG = Path(r"C:\Users\Administrator\.dsh\attachments\v1\objects\58\5829571e1eb4a2282dec648180d61e00b59a8f66acca0a35acc99abddcac9a08")
F_REG = "C:/Windows/Fonts/msyh.ttc"
F_BOLD = "C:/Windows/Fonts/msyhbd.ttc"


def font(size: int, bold: bool = False) -> ImageFont.FreeTypeFont:
    return ImageFont.truetype(F_BOLD if bold else F_REG, size)


def main() -> None:
    base = Image.open(BG).convert("RGBA")
    w, h = base.size
    overlay = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    d = ImageDraw.Draw(overlay)

    # dim the whole scene
    d.rectangle((0, 0, w, h), fill=(0, 6, 12, 148))

    # dialog geometry (game UIMessageBox proportions scaled to this screenshot)
    dw, dh = 900, 320
    x0, y0 = (w - dw) // 2, (h - dh) // 2 - 6
    x1, y1 = x0 + dw, y0 + dh

    # shadow + panel
    d.rounded_rectangle((x0 - 6, y0 - 4, x1 + 6, y1 + 8), radius=12, fill=(0, 0, 0, 110))
    d.rounded_rectangle((x0, y0, x1, y1), radius=8, fill=(19, 32, 40, 252), outline=(42, 80, 96, 255), width=2)

    # corner brackets (cyan)
    c = (104, 200, 226, 235)
    L = 46
    bw = 3
    for (cx, cy, sx, sy) in ((x0 + 6, y0 + 6, 1, 1), (x1 - 6, y0 + 6, -1, 1),
                             (x0 + 6, y1 - 6, 1, -1), (x1 - 6, y1 - 6, -1, -1)):
        d.line((cx, cy, cx + sx * L, cy), fill=c, width=bw)
        d.line((cx, cy, cx, cy + sy * L), fill=c, width=bw)

    # title
    title = "蓝图已移动"
    d.text((w // 2, y0 + 56), title, font=font(30, True), fill=(240, 244, 246), anchor="mm")
    d.line((x0 + 60, y0 + 92, x1 - 60, y0 + 92), fill=(52, 92, 108, 160), width=1)

    # info icon (cyan ring + i)
    ix, iy, ir = x0 + 78, y0 + 158, 18
    d.ellipse((ix - ir, iy - ir, ix + ir, iy + ir), outline=(104, 200, 226), width=3)
    d.ellipse((ix - 2, iy - 11, ix + 2, iy - 7), fill=(104, 200, 226))
    d.line((ix, iy - 4, ix, iy + 9), fill=(104, 200, 226), width=3)

    # message body (two lines)
    msg1 = "已将「化工厂参数」移动到「化工」。"
    msg2 = "可在左侧目录里继续查看或整理。"
    d.text((x0 + 116, y0 + 130), msg1, font=font(23), fill=(230, 236, 238), anchor="la")
    d.text((x0 + 116, y0 + 172), msg2, font=font(21), fill=(160, 182, 190), anchor="la")

    # OK button (cyan solid, like the game's primary action)
    bx1, by1 = x1 - 52, y1 - 40
    bx0, by0 = bx1 - 150, by1 - 52
    d.rounded_rectangle((bx0, by0, bx1, by1), radius=5, fill=(134, 214, 229))
    d.text(((bx0 + bx1) // 2, (by0 + by1) // 2 - 1), "确定", font=font(24, True), fill=(14, 36, 44), anchor="mm")

    out = Image.alpha_composite(base, overlay).convert("RGB")

    # preview footer ribbon
    ribbon = Image.new("RGBA", (w, 44), (8, 20, 26, 235))
    rd = ImageDraw.Draw(ribbon)
    rd.text((24, 22), "静态预览 · 非 Unity / 游戏内渲染 · 文案为示例（实现时以中文/English 本地化）", font=font(20), fill=(154, 194, 202), anchor="lm")
    out.paste(ribbon.convert("RGB"), (0, h - 44))

    OUT.parent.mkdir(parents=True, exist_ok=True)
    out.save(OUT)
    print("wrote", OUT, out.size)


if __name__ == "__main__":
    main()
