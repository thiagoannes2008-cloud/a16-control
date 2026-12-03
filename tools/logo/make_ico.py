# Genera app.ico, app.png y el logo del README a partir del render de Blender.
# Uso: python make_ico.py logo-1024.png <carpeta Assets> <docs/img>
import sys
from PIL import Image, ImageFilter

src, assets, docs = sys.argv[1:4]
im = Image.open(src).convert("RGBA")
im = im.crop(im.getbbox())                      # quita el margen transparente
side = max(im.size)
sq = Image.new("RGBA", (side, side)); sq.paste(im, ((side - im.width) // 2, (side - im.height) // 2))

sizes = [256, 128, 96, 64, 48, 40, 32, 24, 20, 16]
frames = []
for s in sizes:
    f = sq.resize((s, s), Image.LANCZOS)
    if s <= 48:                                  # nitidez extra en tamaños pequeños
        f = f.filter(ImageFilter.UnsharpMask(radius=0.6, percent=60, threshold=1))
    frames.append(f)
frames[0].save(f"{assets}/app.ico", format="ICO", sizes=[(s, s) for s in sizes], append_images=frames[1:])
frames[0].save(f"{assets}/app.png")
sq.resize((512, 512), Image.LANCZOS).save(f"{docs}/logo.png")
# vista de control de tamaños pequeños
strip = Image.new("RGBA", (sum(sizes) + 10 * len(sizes), 256), (32, 32, 32, 255))
x = 0
for s, f in zip(sizes, frames):
    strip.alpha_composite(f, (x, 256 - s)); x += s + 10
strip.save(f"{docs}/../../tools/logo/tamanos.png")
print("ok")
