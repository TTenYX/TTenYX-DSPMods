from pathlib import Path
from PIL import Image, ImageDraw

# Original graphic, generated entirely from geometric primitives.
size = 1024
image = Image.new('RGBA', (size, size))
draw = ImageDraw.Draw(image)
draw.rounded_rectangle((24, 24, 1000, 1000), 170, fill='#102a37', outline='#509681', width=25)
draw.rounded_rectangle((59, 59, 965, 965), 148, outline='#2c5861', width=7)
for shape, color in (
    (((154, 666), (302, 534), (428, 654), (386, 805), (233, 832)), '#387c69'),
    (((380, 706), (521, 575), (672, 694), (614, 845), (475, 864)), '#65ba82'),
    (((653, 635), (789, 493), (884, 654), (807, 791), (695, 777)), '#499581'),
):
    draw.polygon(shape, fill=color, outline='#99dcc0', width=15)
# Amber drill and its two mounting wings.
draw.rounded_rectangle((196, 208, 827, 420), 45, fill='#eca942', outline='#ffe0a0', width=17)
draw.rounded_rectangle((269, 265, 754, 360), 22, fill='#173944')
draw.polygon(((423, 416), (607, 416), (591, 493), (556, 548), (511, 618), (462, 548), (431, 491)), fill='#efb456')
draw.line(((436, 490), (583, 468)), fill='#8b572d', width=17)
draw.line(((464, 547), (553, 526)), fill='#8b572d', width=15)
draw.rounded_rectangle((326, 287, 442, 333), 15, fill='#79d9ac')
draw.rounded_rectangle((467, 287, 583, 333), 15, fill='#79d9ac')
draw.rounded_rectangle((608, 287, 693, 333), 15, fill='#79d9ac')
image.resize((256, 256), Image.Resampling.LANCZOS).save(Path(__file__).resolve().parent.parent / 'icon.png')
