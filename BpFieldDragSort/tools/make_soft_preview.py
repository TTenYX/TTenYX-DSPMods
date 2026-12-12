"""Compare current vs softened grip bars on the user's real in-game crop. Dev tool only."""
from pathlib import Path

from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parents[1]
BASE = Path(r"C:\Users\Administrator\.dsh\attachments\v1\objects\15\155c32063f3462fb7409e2d9c3686ae65d35217f813ef57a6ec2ecf988c4ed93")
OUT = ROOT / "tools" / "preview-soft-grip.png"

# the three thick bright bars in the crop, and the region to repaint behind them
BAR_BAND = (66, 8, 212, 46)


def main():
    img = Image.open(BASE).convert("RGBA")
    # sample the plate colour just below the bars
    plate = img.getpixel((120, 50))
    d = ImageDraw.Draw(img)
    d.rectangle([BAR_BAND[0] - 2, BAR_BAND[1] - 2, BAR_BAND[2] + 2, BAR_BAND[3] + 2], fill=plate)
    # softened: 1px, dim, tighter
    cy = (BAR_BAND[1] + BAR_BAND[3]) // 2
    for k in (-4, 0, 4):
        d.line([BAR_BAND[0], cy + k, BAR_BAND[2], cy + k], fill=(200, 206, 214, 110))
    out = img.resize((img.width * 2, img.height * 2), Image.LANCZOS)
    out.convert("RGB").save(OUT, quality=95)
    print(OUT)


if __name__ == "__main__":
    main()
