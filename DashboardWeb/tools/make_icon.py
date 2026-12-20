from PIL import Image, ImageDraw, ImageFont
S = 4
W = 256
img = Image.new('RGBA', (W * S, W * S), (0, 0, 0, 0))
d = ImageDraw.Draw(img)

def rr(x, y, w, h, r, fill, outline=None, width=1):
    d.rounded_rectangle([x * S, y * S, (x + w) * S, (y + h) * S], r * S, fill=fill, outline=outline, width=width * S)

# Panel
rr(8, 8, 240, 240, 44, (10, 22, 36, 255), (44, 92, 128, 255), 3)
# inner grid
for i in range(1, 6):
    x = 8 + i * 40
    d.line([x * S, 30 * S, x * S, 226 * S], fill=(28, 58, 84, 255), width=S)
for j in range(1, 5):
    y = 8 + 40 + j * 34
    d.line([30 * S, y * S, 226 * S, y * S], fill=(24, 52, 78, 255), width=S)
# bars
bars = [(44, 150, 20, 60), (76, 120, 20, 90), (108, 138, 20, 72), (140, 96, 20, 114), (172, 118, 20, 92)]
for x, y, w, h in bars:
    rr(x, y, w, h, 4, (52, 116, 158, 255))
    rr(x, y, w, max(8, h // 2), 4, (111, 220, 255, 255))
# consume overlay bars
cons = [(44, 186, 20, 24), (76, 186, 20, 24), (108, 186, 20, 24), (140, 186, 20, 24), (172, 186, 20, 24)]
for x, y, w, h in cons:
    rr(x, y, w, h, 4, (255, 179, 122, 255))
# reference line
d.line([36 * S, 92 * S, 214 * S, 92 * S], fill=(159, 179, 200, 220), width=2 * S)
# title bar
rr(20, 20, 216, 44, 12, (18, 44, 68, 255), (56, 118, 156, 255), 2)
rr(30, 34, 10, 16, 3, (111, 220, 255, 255))
rr(46, 34, 10, 16, 3, (111, 220, 255, 255))
rr(62, 34, 10, 16, 3, (111, 220, 255, 255))
text = "WEB"
try:
    font = ImageFont.truetype("C:/Windows/Fonts/bahnschrift.ttf", 34 * S)
except Exception:
    font = ImageFont.load_default()
d.text((150 * S, 42 * S), text, font=font, fill=(200, 232, 255, 255))
img = img.resize((W, W), Image.Resampling.LANCZOS)
img.save(r"K:\戴森球计划\【MOD】修改仓库\1.我的MOD\DashboardWeb\icon.png")
print("icon written")
