"""Draw DarkFogTarget's 256 px package icon from geometry only (Pillow)."""
from math import cos, pi, sin
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

OUT = Path(__file__).resolve().parents[1] / 'icon.png'
S = 4
CX, CY = 128, 106


def box(x, y, r):
    return tuple(round(n * S) for n in (x - r, y - r, x + r, y + r))


def points(coords):
    return [(round(x * S), round(y * S)) for x, y in coords]


def draw():
    ink, gold, white = '#081426', '#ff9946', '#e4fcff'
    size = 256 * S
    gradient = Image.radial_gradient('L').resize((size, size))
    image = Image.composite(Image.new('RGB', gradient.size, '#03091b'),
                            Image.new('RGB', gradient.size, '#16445c'), gradient)
    pen = ImageDraw.Draw(image)
    for x, y, r in [(24, 62, 2), (68, 18, 1), (37, 120, 1), (225, 101, 2),
                    (201, 176, 1), (51, 183, 2), (218, 33, 1), (178, 12, 1)]:
        pen.ellipse(box(x, y, r), '#8cdaeb')
    for x, y, r in [(45, 37, 7), (226, 154, 5)]:
        pen.polygon(points((x + cos(a*pi/4) * (r if a%2 == 0 else 1.6),
                            y + sin(a*pi/4) * (r if a%2 == 0 else 1.6)) for a in range(8)), white)

    # The ring crosses behind the planet on its far side and in front on its near side.
    def orbit(start, end, color, width):
        def point(t):
            t *= pi / 180
            return CX + 108*cos(t) + 9*sin(t), CY - 38*cos(t) + 25*sin(t)
        pen.line(points(point(t) for t in range(start, end + 1)), color, width*S, joint='curve')

    orbit(180, 360, '#428ca7', 5)
    # Offset dawn light, dark limb, thin atmospheric rim.
    pen.ellipse(box(CX, CY, 60), '#5adcec')
    for r in range(58*S, 0, -1):
        t = 1 - r / (58*S)
        color = tuple(round(a + (b-a)*t) for a, b in zip((12, 50, 95), (113, 255, 236)))
        pen.ellipse(box(CX - 37*t, CY - 37*t, r/S), color)
    pen.arc(box(CX, CY, 60), 165, 298, white, 3*S)
    orbit(0, 180, ink, 12)
    orbit(0, 180, '#9af8ff', 6)

    # Four separated tracking arcs, with a honeycomb at the aim point.
    for quarter in range(4):
        angle = 90 * quarter
        pen.arc(box(CX, CY, 81), angle + 8, angle + 82, gold, 7*S)
        dx, dy = cos(angle*pi/180), sin(angle*pi/180)
        pen.line(points((CX + dx*r, CY + dy*r) for r in (66, 94)), '#ffca72', 8*S)
    for x, y in [(CX-14, CY-8), (CX+14, CY-8), (CX, CY+16)]:
        for radius, fill in [(19, ink), (14, gold), (8, ink)]:
            pen.polygon(points((x + radius*sin(i*pi/3), y + radius*cos(i*pi/3))
                               for i in range(6)), fill)

    for family in ('arialbd.ttf', 'DejaVuSans-Bold.ttf'):
        try:
            font = ImageFont.truetype(family, 32*S)
            break
        except OSError:
            continue
    else:
        font = ImageFont.load_default(size=32*S)
    x = (size - pen.textlength('DarkFogTarget', font=font)) / 2
    for word, fill in [('DarkFog', white), ('Target', gold)]:
        pen.text((x, 209*S), word, font=font, anchor='lt', fill=fill)
        x += pen.textlength(word, font=font)
    return image.resize((256, 256), Image.Resampling.LANCZOS)


if __name__ == '__main__':
    try:
        draw().save(OUT, optimize=True)
        print(OUT)
    except Exception as exc:
        raise SystemExit(f'Icon generation failed: {exc}') from None
