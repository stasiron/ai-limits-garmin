"""Developer tool: renders the README graphics in docs/ from simulator screenshots.
Usage: python tools/make-readme-art.py docs/src/glance-sim.png docs/src/app-fr965.png docs/src/face-fr965.png docs/src/desktop.png"""
import math, os, sys
from PIL import Image, ImageDraw, ImageFilter, ImageFont

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
DOCS = os.path.join(ROOT, "docs")
BG0, BG1 = (10, 12, 17), (22, 27, 38)
ORANGE, BLUE = (255, 90, 31), (45, 107, 240)
TEXT, MUTED = (236, 238, 242), (140, 147, 160)
F = "C:/Windows/Fonts/"


def font(name, size): return ImageFont.truetype(F + name, size)


def background(w, h):
    im = Image.new("RGB", (w, h))
    px = im.load()
    for y in range(h):
        for x in range(w):
            t = min(1, (x / w * 0.6 + y / h * 0.4))
            px[x, y] = tuple(int(BG0[i] + (BG1[i] - BG0[i]) * t) for i in range(3))
    return im.convert("RGBA")


def glow(im, cx, cy, r, color, alpha=70):
    g = Image.new("RGBA", im.size, (0, 0, 0, 0))
    ImageDraw.Draw(g).ellipse((cx - r, cy - r, cx + r, cy + r), color + (alpha,))
    im.alpha_composite(g.filter(ImageFilter.GaussianBlur(r * 0.45)))


def disc(src, cx, cy, r, size):
    s = Image.open(src).convert("RGB").crop((cx - r, cy - r, cx + r, cy + r)).resize((size, size), Image.LANCZOS)
    m = Image.new("L", (size * 4, size * 4), 0)
    ImageDraw.Draw(m).ellipse((0, 0, size * 4 - 1, size * 4 - 1), 255)
    out = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    out.paste(s, (0, 0), m.resize((size, size), Image.LANCZOS))
    return out


def watch(im, screen, cx, cy, accent):
    """Pastes a round screen with a brushed bezel ring and soft accent glow."""
    s = screen.size[0]
    glow(im, cx, cy, s // 2 + 40, accent, 45)
    d = ImageDraw.Draw(im)
    for i, c in enumerate([(58, 62, 70), (34, 37, 43), (20, 22, 26)]):
        R = s // 2 + 22 - i * 7
        d.ellipse((cx - R, cy - R, cx + R, cy + R), c + (255,))
    im.alpha_composite(screen, (cx - s // 2, cy - s // 2))


def rounded(src_im, radius, shadow=True, pad=40):
    w, h = src_im.size
    m = Image.new("L", (w, h), 0)
    ImageDraw.Draw(m).rounded_rectangle((0, 0, w - 1, h - 1), radius, fill=255)
    card = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    card.paste(src_im.convert("RGB"), (0, 0), m)
    out = Image.new("RGBA", (w + pad * 2, h + pad * 2), (0, 0, 0, 0))
    if shadow:
        sh = Image.new("RGBA", out.size, (0, 0, 0, 0))
        ImageDraw.Draw(sh).rounded_rectangle((pad, pad + 10, pad + w, pad + h + 10), radius, fill=(0, 0, 0, 110))
        out.alpha_composite(sh.filter(ImageFilter.GaussianBlur(18)))
    out.alpha_composite(card, (pad, pad))
    return out


def arc(d, box, start, end, color, width):
    d.arc(box, start, end, fill=color, width=width)


def banner(face):
    W, H = 1600, 520
    im = background(W, H)
    d = ImageDraw.Draw(im)
    watch(im, face.resize((360, 360), Image.LANCZOS), 1230, 260, (90, 60, 140))
    d = ImageDraw.Draw(im)
    d.text((110, 150), "AI Limits", font=font("seguisb.ttf", 92), fill=TEXT)
    d.text((112, 262), "for Garmin", font=font("segoeui.ttf", 54), fill=MUTED)
    d.text((114, 360), "Limity Claude i Antigravity na nadgarstku", font=font("segoeui.ttf", 30), fill=TEXT)
    x = 114
    for label, col in (("Claude", ORANGE), ("Antigravity", BLUE), ("0 tokenów", (120, 200, 140))):
        f = font("seguisb.ttf", 22)
        tw = d.textlength(label, font=f)
        d.rounded_rectangle((x, 418, x + tw + 32, 456), 19, outline=col, width=2)
        d.text((x + 16, 422), label, font=f, fill=col)
        x += tw + 48
    im.convert("RGB").save(os.path.join(DOCS, "banner.png"), optimize=True)


def showcase(glance_src, app, face):
    W, H = 1600, 640
    im = background(W, H)
    # glance: the band of the simulator screenshot as a rounded card
    g = Image.open(glance_src).convert("RGB").crop((180, 316, 526, 424)).resize((450, 140), Image.LANCZOS)
    cx = [300, 800, 1300]
    glow(im, cx[0], 290, 200, ORANGE, 35)
    card = rounded(g, 62, shadow=True, pad=30)
    im.alpha_composite(card, (cx[0] - card.size[0] // 2, 290 - card.size[1] // 2))
    watch(im, app.resize((340, 340), Image.LANCZOS), cx[1], 290, BLUE)
    watch(im, face.resize((340, 340), Image.LANCZOS), cx[2], 290, (120, 70, 160))
    d = ImageDraw.Draw(im)
    for x, t, s in ((cx[0], "Glance", "jedno przewinięcie od tarczy"),
                    (cx[1], "Aplikacja", "paski, czas do resetu, wiek danych"),
                    (cx[2], "Tarcza AI Limits Face", "łuki 0–100 % dla obu usług")):
        for txt, f, col, y in ((t, font("seguisb.ttf", 30), TEXT, 520), (s, font("segoeui.ttf", 22), MUTED, 562)):
            d.text((x - d.textlength(txt, font=f) / 2, y), txt, font=f, fill=col)
    im.convert("RGB").save(os.path.join(DOCS, "showcase.png"), optimize=True)


def flow():
    W, H = 1600, 360
    im = background(W, H)
    d = ImageDraw.Draw(im)
    steps = [("Komputer", "AILimitsAgent.exe", "odczyt co 5 min", ORANGE),
             ("ntfy.sh", "sekretny temat", "= kod parowania", (170, 170, 185)),
             ("Telefon", "Garmin Connect", "Bluetooth", (120, 200, 140)),
             ("Zegarek", "AI Limits", "pobiera co 30 min", BLUE)]
    bw, bh, gap = 300, 170, 66
    x0 = (W - (bw * 4 + gap * 3)) // 2
    y0 = (H - bh) // 2
    for i, (t, a, b, col) in enumerate(steps):
        x = x0 + i * (bw + gap)
        d.rounded_rectangle((x, y0, x + bw, y0 + bh), 26, fill=(28, 33, 45), outline=(52, 58, 72), width=2)
        d.rounded_rectangle((x, y0, x + 8, y0 + bh), 4, fill=col)
        d.text((x + 34, y0 + 26), t, font=font("seguisb.ttf", 34), fill=TEXT)
        d.text((x + 34, y0 + 82), a, font=font("segoeui.ttf", 24), fill=col)
        d.text((x + 34, y0 + 118), b, font=font("segoeui.ttf", 22), fill=MUTED)
        if i < 3:
            ax = x + bw + 12
            ay = y0 + bh // 2
            d.line((ax, ay, ax + gap - 26, ay), fill=MUTED, width=3)
            d.polygon([(ax + gap - 24, ay - 9), (ax + gap - 10, ay), (ax + gap - 24, ay + 9)], fill=MUTED)
    f = font("segoeui.ttf", 22)
    note = "Na zewnątrz trafiają tylko liczby: procenty i czasy resetu. Bez tokenów, haseł i e-maili."
    d.text(((W - d.textlength(note, font=f)) / 2, H - 52), note, font=f, fill=MUTED)
    im.convert("RGB").save(os.path.join(DOCS, "how-it-works.png"), optimize=True)


def desktop(src):
    rounded(Image.open(src), 14, shadow=True, pad=36).save(os.path.join(DOCS, "desktop.png"), optimize=True)


if __name__ == "__main__":
    glance_src, app_src, face_src, desk_src = sys.argv[1:5]
    os.makedirs(DOCS, exist_ok=True)
    app = disc(app_src, 240, 268, 222, 420)
    face = disc(face_src, 235, 235, 222, 420)
    banner(face)
    showcase(glance_src, app, face)
    flow()
    desktop(desk_src)
    print("ok")
