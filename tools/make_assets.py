"""Bikin ikon & gambar wizard installer FotoZoom dari logo Sandy Mind.

python -I tools/make_assets.py   (dijalankan dari folder fotozoom)
"""
from pathlib import Path
from PIL import Image, ImageDraw, ImageFilter

LOGO = Path(r"D:\WORK\startup\WaktuSholatPalu\logo\logo-transparant.png")
OUT = Path(__file__).resolve().parent.parent / "assets"
OUT.mkdir(exist_ok=True)

BG_TOP = (38, 38, 44)
BG_BOT = (8, 8, 10)
WHITE = (255, 255, 255, 255)


def solid_mask(im: Image.Image) -> Image.Image:
    a = im.getchannel("A")
    return a.point(lambda v: 255 if v > 110 else 0)


src = Image.open(LOGO).convert("RGBA")
mask = solid_mask(src)
W, H = src.size
# Logo: lambang "SM" di atas, tulisan "SANDY MIND" di bawah (dipisah di y≈640).
mark_box = mask.crop((0, 0, W, 640)).getbbox()
text_box = mask.crop((0, 640, W, H)).getbbox()
text_box = (text_box[0], text_box[1] + 640, text_box[2], text_box[3] + 640)
full_box = (min(mark_box[0], text_box[0]), mark_box[1], max(mark_box[2], text_box[2]), text_box[3])


def white_from(box) -> Image.Image:
    """Bagian logo jadi putih, alpha asli dipertahankan (tepi tetap halus)."""
    a = src.getchannel("A").crop(box)
    w = Image.new("RGBA", a.size, WHITE)
    w.putalpha(a)
    return w


MARK = white_from(mark_box)
FULL = white_from(full_box)


def gradient(size, top=BG_TOP, bot=BG_BOT) -> Image.Image:
    w, h = size
    g = Image.new("RGBA", size)
    d = ImageDraw.Draw(g)
    for y in range(h):
        t = y / max(1, h - 1)
        c = tuple(int(top[i] + (bot[i] - top[i]) * t) for i in range(3)) + (255,)
        d.line([(0, y), (w, y)], fill=c)
    return g


def fit_paste(canvas: Image.Image, art: Image.Image, max_w: float, max_h: float, cx: float, cy: float):
    s = min(max_w / art.width, max_h / art.height)
    a = art.resize((max(1, round(art.width * s)), max(1, round(art.height * s))), Image.LANCZOS)
    canvas.alpha_composite(a, (round(cx - a.width / 2), round(cy - a.height / 2)))


def icon(size: int) -> Image.Image:
    # Digambar 4x lalu diperkecil agar tepi membulat halus.
    S = size * 4
    c = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    radius = round(S * 0.22)
    m = Image.new("L", (S, S), 0)
    ImageDraw.Draw(m).rounded_rectangle((0, 0, S - 1, S - 1), radius, fill=255)
    bg = gradient((S, S))
    c.paste(bg, (0, 0), m)
    # Ikon kecil: lambang lebih besar supaya tetap terbaca.
    wfrac = 0.86 if size <= 24 else 0.78
    fit_paste(c, MARK, S * wfrac, S * 0.62, S / 2, S / 2)
    return c.resize((size, size), Image.LANCZOS)


sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
icons = [icon(s) for s in sizes]
icons[-1].save(OUT / "icon-256.png")
icons[-1].save(OUT / "FotoZoom.ico", sizes=[(s, s) for s in sizes], append_images=icons[:-1])

# Gambar samping wizard (Inno Setup 6: 164x314 @100%, sediakan beberapa skala DPI).
for scale, name in [(1.0, "wizard-large-100.bmp"), (1.25, "wizard-large-125.bmp"), (1.5, "wizard-large-150.bmp"),
                    (2.0, "wizard-large-200.bmp")]:
    w, h = round(164 * scale), round(314 * scale)
    c = gradient((w, h))
    fit_paste(c, FULL, w * 0.78, h * 0.3, w / 2, h * 0.42)
    c.convert("RGB").save(OUT / name)

# Gambar kecil pojok kanan atas wizard (55x55 @100%).
for scale, name in [(1.0, "wizard-small-100.bmp"), (1.25, "wizard-small-125.bmp"), (1.5, "wizard-small-150.bmp"),
                    (2.0, "wizard-small-200.bmp")]:
    s = round(55 * scale)
    c = Image.new("RGBA", (s, s), (255, 255, 255, 255))
    c.alpha_composite(icon(s))
    c.convert("RGB").save(OUT / name)

print("ok", mark_box, text_box, sorted(p.name for p in OUT.iterdir()))
