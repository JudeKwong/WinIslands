"""Generate Stream Deck icons for the WinIslands plugin (run with Pillow installed)."""
from PIL import Image, ImageDraw
import os

ROOT = os.path.join(os.path.dirname(__file__), "..", "com.judekwong.winislands.sdPlugin", "imgs")
BG = (11, 11, 15, 255)
BLUE = (10, 132, 255)
INDIGO = (94, 92, 230)
WHITE = (255, 255, 255, 255)


def rounded_mask(size, radius):
    m = Image.new("L", (size, size), 0)
    ImageDraw.Draw(m).rounded_rectangle([0, 0, size - 1, size - 1], radius=radius, fill=255)
    return m


def gradient(size, c1, c2):
    img = Image.new("RGBA", (size, size))
    d = ImageDraw.Draw(img)
    for y in range(size):
        t = y / max(1, size - 1)
        d.line([(0, y), (size, y)], fill=(int(c1[0] + (c2[0] - c1[0]) * t),
                                         int(c1[1] + (c2[1] - c1[1]) * t),
                                         int(c1[2] + (c2[2] - c1[2]) * t), 255))
    return img


def island(size, glyph):
    """Dark rounded square with a gradient island pill and a white glyph."""
    img = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    body = Image.new("RGBA", (size, size), BG)
    img.paste(body, (0, 0), rounded_mask(size, int(size * 0.22)))

    pad = int(size * 0.14)
    pw, ph = size - pad * 2, int(size * 0.34)
    pill = gradient(pw, BLUE, INDIGO).resize((pw, ph))
    pm = Image.new("L", (pw, ph), 0)
    ImageDraw.Draw(pm).rounded_rectangle([0, 0, pw - 1, ph - 1], radius=ph // 2, fill=255)
    img.paste(pill, (pad, (size - ph) // 2), pm)

    d = ImageDraw.Draw(img)
    cx, cy = size / 2, size / 2
    s = size
    if glyph == "arrow":
        w = s * 0.07
        d.polygon([(cx, cy - s * 0.11), (cx + s * 0.09, cy + s * 0.02), (cx + s * 0.028, cy + s * 0.02),
                   (cx + s * 0.028, cy + s * 0.115), (cx - s * 0.028, cy + s * 0.115), (cx - s * 0.028, cy + s * 0.02),
                   (cx - s * 0.09, cy + s * 0.02)], fill=WHITE)
        _ = w
    elif glyph == "clip":
        bw, bh = s * 0.20, s * 0.24
        d.rounded_rectangle([cx - bw / 2, cy - bh / 2 + s * 0.02, cx + bw / 2, cy + bh / 2], radius=s * 0.04,
                            outline=WHITE, width=max(2, int(s * 0.035)))
        d.rounded_rectangle([cx - s * 0.06, cy - bh / 2 - s * 0.03, cx + s * 0.06, cy - bh / 2 + s * 0.045],
                            radius=s * 0.025, fill=WHITE)
    elif glyph == "bolt":
        d.polygon([(cx + s * 0.03, cy - s * 0.15), (cx - s * 0.09, cy + s * 0.02),
                   (cx - s * 0.005, cy + s * 0.02), (cx - s * 0.04, cy + s * 0.15),
                   (cx + s * 0.09, cy - s * 0.03), (cx + s * 0.005, cy - s * 0.03)], fill=WHITE)
    return img


def save(path, size, glyph=None):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    img = island(size, glyph) if glyph else island(size, "arrow")
    img.save(path)


targets = [
    ("plugin", "arrow"),
    ("category", "arrow"),
    ("actions/push", "arrow"),
    ("actions/clipboard", "clip"),
    ("actions/action", "bolt"),
]

for name, glyph in targets:
    base = os.path.join(ROOT, name.replace("/", os.sep))
    save(base + ".png", 20 if name.startswith("actions/") else 256, glyph)
    save(base + "@2x.png", 40 if name.startswith("actions/") else 512, glyph)
    if name.startswith("actions/"):
        save(base + "_key.png", 72, glyph)
        save(base + "_key@2x.png", 144, glyph)

print("icons written to", os.path.abspath(ROOT))