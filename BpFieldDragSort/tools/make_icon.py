"""Generate the 256x256 package icon styled after the vanilla blueprint property rows. Dev tool only."""
from pathlib import Path

from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / "icon.png"
S = 4
SIZE = 256 * S

# Palette picked from the vanilla Blueprint Browser window (in-game screenshot).
BG = (35, 40, 56, 255)          # window dark indigo
ROW = (56, 63, 80, 255)         # property input field
ROW_BORDER = (143, 160, 184, 255)
DRAG_ROW = (52, 96, 150, 255)
DRAG_BORDER = (77, 184, 255, 255)
GAP = (77, 184, 255, 150)
CHIP = (30, 34, 44, 230)
HANDLE = (225, 232, 240, 255)
NAME_BAR = (222, 228, 236, 235)
VALUE_BAR = (150, 160, 175, 200)


def row(d, x0, y0, x1, y1, dragging=False, offset=0):
    x0 += offset
    x1 += offset
    fill = DRAG_ROW if dragging else ROW
    border = DRAG_BORDER if dragging else ROW_BORDER
    d.rounded_rectangle([x0 * S, y0 * S, x1 * S, y1 * S], radius=6 * S,
                        fill=fill, outline=border, width=S)
    # two-line "text": name bar + muted value bar
    d.rounded_rectangle([(x0 + 10) * S, (y0 + 7) * S, (x0 + 66) * S, (y0 + 13) * S],
                        radius=3 * S, fill=NAME_BAR)
    d.rounded_rectangle([(x0 + 10) * S, (y0 + 19) * S, (x0 + 110) * S, (y0 + 25) * S],
                        radius=3 * S, fill=VALUE_BAR)
    # always-on drag handle chip at the row's right end
    cy = y0 + (y1 - y0) // 2
    hx1 = x1 - 6
    hx0 = hx1 - 20
    d.rounded_rectangle([hx0 * S, (cy - 8) * S, hx1 * S, (cy + 8) * S], radius=4 * S, fill=CHIP)
    for k in (-6, 0, 6):
        d.rounded_rectangle([(hx0 + 4) * S, (cy + k - 1) * S, (hx1 - 4) * S, (cy + k + 1) * S],
                            radius=S, fill=HANDLE)


def main():
    img = Image.new("RGBA", (SIZE, SIZE), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    d.rounded_rectangle([6 * S, 6 * S, 250 * S, 250 * S], radius=22 * S, fill=BG)
    # faint blueprint grid on the window background
    for gx in range(30, 250, 28):
        d.line([gx * S, 14 * S, gx * S, 242 * S], fill=(255, 255, 255, 14), width=S)
    for gy in range(30, 250, 28):
        d.line([14 * S, gy * S, 242 * S, gy * S], fill=(255, 255, 255, 14), width=S)

    # insertion gap bar between row 1 and row 2
    d.rounded_rectangle([26 * S, 84 * S, 216 * S, 92 * S], radius=3 * S, fill=GAP)

    row(d, 24, 38, 208, 74)                        # row 1: normal
    row(d, 24, 98, 208, 134, dragging=True, offset=6 * S // S)  # row 2: being dragged
    row(d, 24, 158, 208, 194)                      # row 3: normal

    # "new property" empty slot, like the vanilla 新属性 rows
    d.rounded_rectangle([24 * S, 200 * S, 208 * S, 228 * S], radius=6 * S,
                        fill=(48, 54, 70, 255), outline=(110, 125, 150, 160), width=S)

    img = img.resize((256, 256), Image.LANCZOS)
    img.save(OUT)
    print(OUT)


if __name__ == "__main__":
    main()
