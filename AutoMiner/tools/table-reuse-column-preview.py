# Static (non-Unity) preview of the planned extra table column between
# "effective mined veins" and "miners": reuse count = effective - covered.
# Numbers are the user's own iron-deposit run, so the column reads as a real case.
from PIL import Image, ImageDraw, ImageFont

FONT = "C:/Windows/Fonts/msyh.ttc"
FONTB = "C:/Windows/Fonts/msyhbd.ttc"

BG = (26, 24, 22)
PANEL = (52, 44, 40)
HEAD = (44, 37, 34)
ROW = (46, 39, 36)
ALT = (50, 42, 38)
LINE = (78, 66, 58)
INK = (238, 232, 224)
HINT = (196, 184, 172)
ACCENT = (255, 176, 92)
GREEN = (128, 214, 128)
NEW = (120, 190, 255)


def font(size, bold=False):
    return ImageFont.truetype(FONTB if bold else FONT, size)


def text(d, xy, s, size, color, bold=False, anchor="la"):
    d.text(xy, s, font=font(size, bold), fill=color, anchor=anchor)


def main():
    width, height = 1180, 460
    img = Image.new("RGB", (width, height), BG)
    d = ImageDraw.Draw(img)
    d.rounded_rectangle([10, 10, width - 10, height - 10], radius=8, fill=PANEL, outline=(120, 92, 72), width=1)
    text(d, (32, 26), "行星批量采矿", 22, INK, bold=True)
    text(d, (32, 62), "Giausar - III 号星", 18, HINT)

    # Column geometry copied from the live panel, plus the new one.
    cols = [("矿脉数量", 250, "right"), ("已覆盖矿脉数", 390, "right"), ("等效开采矿脉数", 545, "right"),
            ("复用矿脉数", 690, "right"), ("矿机数量", 810, "center"), ("理论产量 /min", 1130, "right")]
    top = 100
    d.rectangle([20, top, width - 20, top + 38], fill=HEAD)
    for name, x, align in cols:
        tone = NEW if name == "复用矿脉数" else HINT
        anchor = {"right": "ra", "center": "ma", "left": "la"}[align]
        text(d, (x - 8 if align == "right" else x, top + 19), name, 15, tone, bold=True, anchor=anchor)

    rows = [
        ("#04", "铁矿脉", "13", "13", "18", "2", "207,900"),
        ("#03", "铁矿脉", "13", "13", "17", "2", "196,350"),
        ("#02", "铁矿脉", "14", "14", "14", "1", "161,700"),
        ("#01", "铁矿脉", "13", "13", "13", "1", "150,150"),
    ]
    y = top + 38
    for i, (idx, name, total, covered, effective, miners, rate) in enumerate(rows):
        d.rectangle([20, y, width - 20, y + 40], fill=ROW if i % 2 == 0 else ALT)
        d.line([20, y + 40, width - 20, y + 40], fill=LINE)
        text(d, (32, y + 11), idx, 15, HINT)
        text(d, (78, y + 11), name, 15, INK)
        reuse = str(int(effective.replace(",", "")) - int(covered.replace(",", "")))
        text(d, (242, y + 11), total, 15, GREEN, anchor="ra")
        text(d, (382, y + 11), covered, 15, GREEN, anchor="ra")
        text(d, (537, y + 11), effective, 15, ACCENT if effective != covered else INK, anchor="ra")
        text(d, (682, y + 11), reuse, 15, NEW if reuse != "0" else HINT, anchor="ra")
        text(d, (810, y + 11), miners, 15, INK, anchor="ma")
        text(d, (1122, y + 11), rate, 15, INK, anchor="ra")
        y += 40

    d.line([20, y + 4, width - 20, y + 4], fill=LINE)
    text(d, (32, y + 16), "合计", 15, HINT)
    text(d, (242, y + 16), "53", 15, GREEN, anchor="ra")
    text(d, (382, y + 16), "53", 15, GREEN, anchor="ra")
    text(d, (537, y + 16), "62", 15, ACCENT, anchor="ra")
    text(d, (682, y + 16), "9", 15, NEW, anchor="ra")
    text(d, (810, y + 16), "6", 15, INK, anchor="ma")
    text(d, (1122, y + 16), "716,100", 15, INK, anchor="ra")

    text(d, (32, y + 56), "新增列 = 等效开采矿脉数 − 已覆盖矿脉数：为 0 表示该簇没有两台共享矿点，非 0 就是两台机器重复绑定的矿点次数。",
         14, HINT)
    text(d, (32, y + 80), "静态示意，非 Unity 渲染；数据取自本轮实机铁矿截图。", 13, (150, 138, 126))
    img.save("AutoMiner/docs/previews/table-reuse-column-preview.png")
    print("saved")


if __name__ == "__main__":
    main()
