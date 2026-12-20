from pathlib import Path

from PIL import Image, ImageDraw

OUT = Path(__file__).resolve().parents[1] / "icon.png"
FLOW_ICON = (Path(__file__).resolve().parents[3] / "12.分类图标库" / "建筑" / "流速器__2030.png")
S = 4
W = 256 * S


def main():
    img = Image.new("RGB", (W, W), (12, 20, 36))
    px = img.load()
    for y in range(W):
        t = y / (W - 1)
        for x in range(W):
            glow = max(0.0, 1.0 - (((x - W * 0.5) / (W * 0.62)) ** 2 + ((y - W * 0.45) / (W * 0.55)) ** 2))
            px[x, y] = (
                int(10 + 15 * t + 10 * glow),
                int(24 + 20 * t + 30 * glow),
                int(42 + 26 * t + 38 * glow),
            )

    d = ImageDraw.Draw(img, "RGBA")
    # Track-like ring.
    d.ellipse((W * 0.12, W * 0.12, W * 0.88, W * 0.88), outline=(74, 205, 231, 70), width=W // 34)
    d.ellipse((W * 0.17, W * 0.17, W * 0.83, W * 0.83), fill=(17, 31, 52, 235), outline=(102, 225, 243, 255), width=W // 80)

    # Two flow arrows: one cyan (consume) and one amber (generate).
    # Enlarged inside the fixed circular frame to match the approved icon.
    cy = W * 0.35
    d.line([(W * 0.20, cy), (W * 0.70, cy)], fill=(86, 224, 241, 255), width=W // 12)
    d.polygon([(W * 0.70, cy - W * 0.12), (W * 0.835, cy), (W * 0.70, cy + W * 0.12)], fill=(86, 224, 241, 255))

    gy = W * 0.61
    d.line([(W * 0.785, gy), (W * 0.30, gy)], fill=(247, 197, 107, 255), width=W // 12)
    d.polygon([(W * 0.30, gy - W * 0.12), (W * 0.16, gy), (W * 0.30, gy + W * 0.12)], fill=(247, 197, 107, 255))

    # Central coin.
    cx, cyc, r = W * 0.5, W * 0.48, W * 0.265
    d.ellipse((cx - r, cyc - r, cx + r, cyc + r), fill=(245, 191, 75, 255), outline=(255, 235, 176, 255), width=W // 96)
    d.ellipse((cx - r * 0.78, cyc - r * 0.78, cx + r * 0.78, cyc + r * 0.78), outline=(127, 83, 22, 210), width=W // 150)
    # Replace the former central glyph with the vanilla flow-monitor building
    # icon. Keep the gold medallion and all surrounding artwork unchanged.
    flow = Image.open(FLOW_ICON).convert("RGBA")
    flow_size = int(round(W * 0.48))
    flow = flow.resize((flow_size, flow_size), Image.Resampling.LANCZOS)
    img.paste(flow, (int(round(cx - flow_size / 2)), int(round(cyc - flow_size / 2))), flow)

    # Small cyan corner brackets suggest a monitor window.
    for x0, y0, dx, dy in ((W * 0.07, W * 0.07, 1, 1), (W * 0.93, W * 0.07, -1, 1),
                            (W * 0.07, W * 0.93, 1, -1), (W * 0.93, W * 0.93, -1, -1)):
        d.line([(x0, y0), (x0 + dx * W * 0.10, y0)], fill=(124, 232, 245, 230), width=W // 80)
        d.line([(x0, y0), (x0, y0 + dy * W * 0.10)], fill=(124, 232, 245, 230), width=W // 80)

    img = img.resize((256, 256), Image.Resampling.LANCZOS)
    img.save(OUT, "PNG")
    print(OUT)


if __name__ == "__main__":
    main()
