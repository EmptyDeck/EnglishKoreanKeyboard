"""Draw every icon of the app into assets/. usage: python tools/make_icons.py (needs Pillow)."""
import math
import os

from PIL import Image, ImageChops, ImageDraw, ImageFilter, ImageFont

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT = os.path.join(ROOT, "assets")
FONTS = r"C:\Windows\Fonts"
S = 4096  # draw large, scale down


def font(size, weight="ExtraBold"):
    f = ImageFont.truetype(os.path.join(FONTS, "NotoSansKR-VF.ttf"), size)
    f.set_variation_by_axes([{"Bold": 700, "ExtraBold": 800, "Black": 900}[weight]])
    return f


def gradient(size, top, bottom):
    """Diagonal gradient from the top-left to the bottom-right corner."""
    small = Image.new("RGBA", (256, 256))
    px = small.load()
    for y in range(256):
        for x in range(256):
            t = (x + y) / 510
            px[x, y] = tuple(round(a + (b - a) * t) for a, b in zip(top, bottom)) + (255,)
    return small.resize((size, size), Image.BICUBIC)


def rounded(size, box, radius):
    mask = Image.new("L", (size, size), 0)
    ImageDraw.Draw(mask).rounded_rectangle(box, radius, fill=255)
    return mask


def shadow(canvas, mask, dy, blur, alpha):
    layer = Image.new("RGBA", canvas.size, (10, 16, 60, 0))
    layer.putalpha(ImageChops.offset(mask, 0, dy).filter(ImageFilter.GaussianBlur(blur)).point(lambda v: v * alpha // 255))
    canvas.alpha_composite(layer)


def keycap(canvas, box, radius, face_top, face_bottom, edge, glyph, color, glyph_size):
    x0, y0, x1, y1 = box
    depth = (y1 - y0) // 11
    body = rounded(S, box, radius)
    shadow(canvas, body, S // 45, S // 55, 110)
    canvas.paste(Image.new("RGBA", (S, S), edge), (0, 0), body)          # key side
    face = rounded(S, (x0, y0, x1, y1 - depth), radius)
    canvas.paste(gradient(S, face_top, face_bottom), (0, 0), face)       # key top
    ImageDraw.Draw(canvas).text(((x0 + x1) // 2, (y0 + y1 - depth) // 2), glyph, font=font(glyph_size), fill=color, anchor="mm")


def arrow(draw, center, radius, start, end, width, color):
    """Arc with a head at `end`, angles in degrees, clockwise."""
    cx, cy = center
    draw.arc((cx - radius, cy - radius, cx + radius, cy + radius), start, end, fill=color, width=width)
    r = radius - width / 2
    a = math.radians(start)
    sx, sy = cx + r * math.cos(a), cy + r * math.sin(a)
    draw.ellipse((sx - width / 2, sy - width / 2, sx + width / 2, sy + width / 2), fill=color)
    a = math.radians(end)
    px, py = cx + r * math.cos(a), cy + r * math.sin(a)
    tx, ty = -math.sin(a), math.cos(a)      # direction of travel
    nx, ny = math.cos(a), math.sin(a)
    h = width * 1.35
    draw.polygon([(px + tx * h * 1.25, py + ty * h * 1.25), (px + nx * h, py + ny * h), (px - nx * h, py - ny * h)], fill=color)


def app_icon():
    """Full-bleed tile: an 'A' key behind, a '한' key in front, two swap arrows."""
    tile = gradient(S, (92, 124, 255), (92, 45, 190))
    glow = Image.new("L", (S, S), 0)
    ImageDraw.Draw(glow).ellipse((-S // 4, -S // 2, S * 3 // 4, S // 2), fill=70)
    tile.alpha_composite(Image.merge("RGBA", [Image.new("L", (S, S), 255)] * 3 + [glow.filter(ImageFilter.GaussianBlur(S // 12))]))

    u = S / 1024
    k = lambda *v: tuple(int(n * u) for n in v)
    keycap(tile, k(150, 150, 590, 590), int(92 * u), (176, 190, 255), (150, 160, 246), (112, 112, 214, 255), "A", (50, 40, 130), int(270 * u))
    keycap(tile, k(400, 400, 882, 882), int(100 * u), (255, 255, 255), (232, 236, 255), (183, 190, 232, 255), "한", (55, 45, 160), int(300 * u))
    d = ImageDraw.Draw(tile)
    arrow(d, k(596, 316), int(188 * u), 282, 350, int(48 * u), (255, 255, 255, 255))
    arrow(d, k(428, 714), int(188 * u), 102, 170, int(48 * u), (255, 255, 255, 255))
    return tile


def mac_icon(tile):
    """Apple's grid: an 824pt squircle on a 1024pt canvas with a soft shadow."""
    u = S / 1024
    box = (int(100 * u), int(100 * u), int(924 * u), int(924 * u))
    mask = rounded(S, box, int(186 * u))
    canvas = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    shadow(canvas, mask, int(12 * u), int(14 * u), 90)
    content = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    content.paste(tile.resize((box[2] - box[0],) * 2, Image.LANCZOS), box[:2])
    canvas.paste(content, (0, 0), mask)
    return canvas


def windows_icon(tile):
    mask = rounded(S, (0, 0, S - 1, S - 1), S * 2 // 10)
    canvas = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    canvas.paste(tile, (0, 0), mask)
    return canvas


def tray_icon(top, bottom):
    """16-32px: only one big glyph survives."""
    canvas = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    canvas.paste(gradient(S, top, bottom), (0, 0), rounded(S, (0, 0, S - 1, S - 1), S * 22 // 100))
    ImageDraw.Draw(canvas).text((S // 2, S // 2), "한", font=font(S * 76 // 100, "Black"), fill="white", anchor="mm")
    return canvas


def menu_bar(paused):
    """macOS template image: black on clear; a filled key with the glyph cut out."""
    w, h = S, S
    alpha = Image.new("L", (w, h), 0)
    d = ImageDraw.Draw(alpha)
    box = (S * 4 // 100, S * 8 // 100, S * 96 // 100, S * 92 // 100)
    if paused:
        d.rounded_rectangle(box, S * 20 // 100, outline=255, width=S * 7 // 100)
        d.text((S // 2, S // 2), "한", font=font(S * 54 // 100, "Bold"), fill=255, anchor="mm")
    else:
        d.rounded_rectangle(box, S * 20 // 100, fill=255)
        d.text((S // 2, S // 2), "한", font=font(S * 62 // 100, "Black"), fill=0, anchor="mm")
    image = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    image.putalpha(alpha)
    return image


def save(image, name, size):
    image.resize((size, size), Image.LANCZOS).save(os.path.join(OUT, name))


def main():
    os.makedirs(OUT, exist_ok=True)
    tile = app_icon()
    mac = mac_icon(tile)
    win = windows_icon(tile)
    save(mac, "icon-mac-1024.png", 1024)
    on = tray_icon((76, 116, 255), (92, 45, 190))
    off = tray_icon((160, 164, 176), (104, 108, 120))
    sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
    # Small sizes use the single-glyph drawing, large ones the full artwork.
    frames = [(on if s <= 32 else win).resize((s, s), Image.LANCZOS) for s in sizes]
    frames[-1].save(os.path.join(OUT, "app.ico"), sizes=[(s, s) for s in sizes], append_images=frames[:-1])
    for image, name in ((on, "tray-on.ico"), (off, "tray-off.ico")):
        frames = [image.resize((s, s), Image.LANCZOS) for s in sizes[:6]]
        frames[-1].save(os.path.join(OUT, name), sizes=[(s, s) for s in sizes[:6]], append_images=frames[:-1])
    for paused, name in ((False, "menubar"), (True, "menubar-paused")):
        image = menu_bar(paused)
        save(image, f"{name}.png", 18)
        save(image, f"{name}@2x.png", 36)

    # Contact sheet for review by eye.
    sheet = Image.new("RGBA", (1100, 420), (236, 236, 240, 255))
    for x, image, size in ((20, mac, 380), (420, win, 256), (700, win, 128), (850, win, 64), (940, on, 32), (990, off, 32), (1040, on, 16)):
        sheet.alpha_composite(image.resize((size, size), Image.LANCZOS), (x, 20))
    for x, paused in ((700, False), (800, True)):
        sheet.alpha_composite(menu_bar(paused).resize((72, 72), Image.LANCZOS), (x, 320))
    sheet.save(os.path.join(OUT, "preview.png"))


if __name__ == "__main__":
    main()
