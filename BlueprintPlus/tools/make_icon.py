"""Generate the BlueprintPlus icon (user-approved candidate 02, 2027-01-02).

Composition: blueprint-grid background with a dark navy emblem plate carrying a
bold white "BP" and a large amber "+" badge, and a bottom nameplate reading
"BlueprintPlus".

Run: python -X utf8 -B BlueprintPlus/tools/make_icon.py
Output: BlueprintPlus/icon.png (256x256 RGBA)
"""
from pathlib import Path

from PIL import Image, ImageDraw, ImageFilter, ImageFont

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / "icon.png"
S = 4  # supersampling factor (render at 1024, downsample to 256)
FONT_BOLD = r"C:\Windows\Fonts\arialbd.ttf"
FONT_TECH = r"C:\Windows\Fonts\bahnschrift.ttf"
CYAN_SOFT = (130, 215, 245, 255)
AMBER = (255, 184, 66, 255)
AMBER_DARK = (224, 132, 22, 255)
WHITE = (246, 251, 255, 255)


def font(path, size):
    return ImageFont.truetype(path, int(round(size * S)))


class P:
    """Logical 256x256 coordinate painter on a 1024x1024 canvas."""

    def __init__(self, img):
        self.img = img
        self.d = ImageDraw.Draw(img)

    @staticmethod
    def _b(box):
        return tuple(int(round(v * S)) for v in box)

    @staticmethod
    def _pts(pts):
        return [(int(round(x * S)), int(round(y * S))) for x, y in pts]

    def rr(self, x0, y0, x1, y1, r, fill=None, outline=None, w=1):
        self.d.rounded_rectangle(self._b((x0, y0, x1, y1)), radius=int(round(r * S)),
                                 fill=fill, outline=outline, width=max(1, int(round(w * S))))

    def rect(self, x0, y0, x1, y1, fill=None, outline=None, w=1):
        self.d.rectangle(self._b((x0, y0, x1, y1)), fill=fill, outline=outline,
                         width=max(1, int(round(w * S))))

    def circle(self, cx, cy, r, fill=None, outline=None, w=1):
        self.d.ellipse(self._b((cx - r, cy - r, cx + r, cy + r)), fill=fill, outline=outline,
                       width=max(1, int(round(w * S))))

    def line(self, pts, fill, w=1):
        self.d.line(self._pts(pts), fill=fill, width=max(1, int(round(w * S))), joint="curve")

    def poly(self, pts, fill=None, outline=None, w=1):
        p = self._pts(pts)
        self.d.polygon(p, fill=fill)
        if outline:
            self.d.line(p + [p[0]], fill=outline, width=max(1, int(round(w * S))), joint="curve")

    def text(self, x, y, s, fnt, size, fill=WHITE, anchor="mm", stroke_w=0, stroke_fill=None):
        self.d.text((int(x * S), int(y * S)), s, font=font(fnt, size), fill=fill, anchor=anchor,
                    stroke_width=int(round(stroke_w * S)), stroke_fill=stroke_fill)

    def shadow(self, draw_fn, blur=5, dx=0, dy=4, alpha=130):
        layer = Image.new("RGBA", self.img.size, (0, 0, 0, 0))
        saved_img, saved_d = self.img, self.d
        self.img, self.d = layer, ImageDraw.Draw(layer)
        draw_fn(self)
        self.img, self.d = saved_img, saved_d
        a = layer.getchannel("A").point(lambda v: int(v * alpha / 255))
        black = Image.new("RGBA", layer.size, (0, 8, 20, 255))
        black.putalpha(a)
        black = black.filter(ImageFilter.GaussianBlur(blur * S))
        shifted = Image.new("RGBA", self.img.size, (0, 0, 0, 0))
        shifted.alpha_composite(black, (int(dx * S), int(dy * S)))
        self.img.alpha_composite(shifted)
        self.d = ImageDraw.Draw(self.img)


def gradient_bg(c_top, c_bot):
    W = 256 * S
    strip = Image.new("RGBA", (1, W))
    px = []
    for y in range(W):
        t = y / (W - 1)
        px.append(tuple(int(c_top[i] + (c_bot[i] - c_top[i]) * t) for i in range(4)))
    strip.putdata(px)
    return strip.resize((W, W), Image.Resampling.BILINEAR)


def grid_bg(c_top=(26, 122, 214, 255), c_bot=(14, 86, 172, 255), minor=(120, 198, 255, 42),
            major=(170, 225, 255, 95), step=32, frame=True):
    img = gradient_bg(c_top, c_bot)
    p = P(img)
    for x in range(step, 256, step):
        is_major = (x % (step * 2) == 0)
        col = major if is_major else minor
        w = 1.2 if is_major else 0.7
        p.line([(x, 0), (x, 256)], col, w)
        p.line([(0, x), (256, x)], col, w)
    if frame:
        p.rect(6, 6, 250, 250, outline=(175, 232, 255, 150), w=1.2)
        p.rect(10, 10, 246, 246, outline=(175, 232, 255, 70), w=0.6)
    return p


def draw_plus(p, cx, cy, r, col):
    w = r * 0.36
    p.poly([(cx - w / 2, cy - r), (cx + w / 2, cy - r), (cx + w / 2, cy - w / 2), (cx + r, cy - w / 2),
            (cx + r, cy + w / 2), (cx + w / 2, cy + w / 2), (cx + w / 2, cy + r), (cx - w / 2, cy + r),
            (cx - w / 2, cy + w / 2), (cx - r, cy + w / 2), (cx - r, cy - w / 2), (cx - w / 2, cy - w / 2)], fill=col)


def main() -> None:
    p = grid_bg(c_top=(32, 134, 224, 255), c_bot=(16, 92, 178, 255), minor=(140, 210, 255, 55), major=(185, 232, 255, 110))
    # subtle compass rings in background
    p.circle(128, 112, 94, outline=(200, 240, 255, 70), w=1.2)
    p.circle(128, 112, 70, outline=(200, 240, 255, 45), w=1)

    p.shadow(lambda q: q.rr(20, 24, 236, 168, 26, fill=(0, 0, 0, 255)), blur=7, dy=6, alpha=170)
    # dark navy rounded emblem plate
    p.rr(20, 24, 236, 168, 26, fill=(9, 36, 66, 255), outline=(134, 228, 255, 255), w=2.5)
    p.rr(26, 30, 230, 162, 21, outline=(65, 152, 200, 160), w=1)
    # big amber + badge on right
    p.circle(169, 96, 51, fill=(18, 64, 102, 255), outline=(96, 205, 245, 220), w=1.6)
    p.circle(169, 96, 44, fill=AMBER, outline=(255, 224, 150, 255), w=2)
    p.circle(169, 96, 44, outline=AMBER_DARK, w=2)
    draw_plus(p, 169, 96, 28, (14, 42, 66, 255))
    # BP on left
    p.text(94, 95, "BP", FONT_BOLD, 54, WHITE, stroke_w=0.5, stroke_fill=(0, 0, 0, 0))
    p.text(94, 134, "BLUEPRINT", FONT_TECH, 11, CYAN_SOFT)
    # bottom nameplate banner
    p.shadow(lambda q: q.rr(24, 178, 232, 234, 12, fill=(0, 0, 0, 255)), blur=5, dy=4, alpha=150)
    p.rr(24, 178, 232, 234, 12, fill=(10, 44, 78, 245), outline=AMBER, w=2)
    p.text(128, 206, "BlueprintPlus", FONT_BOLD, 25, WHITE)

    p.img.resize((256, 256), Image.Resampling.LANCZOS).save(OUT)
    print(OUT)


if __name__ == "__main__":
    main()
