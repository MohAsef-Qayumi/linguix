"""Builds the Linguix icon files from the artwork in assets/linguix-source.png.

Cuts out the rounded tile, makes the corners transparent, and writes:
  assets/linguix.png      512 px (README, previews)
  assets/linguix-128.png  128 px (embedded in the app)
  assets/linguix.ico      16-256 px (exe + Windows)

Run:  python tools/make-icon.py      (needs Pillow: pip install pillow)
"""
import io
import os
import struct

from PIL import Image, ImageDraw, ImageEnhance, ImageFilter

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
ASSETS = os.path.join(ROOT, "assets")

# where the rounded tile sits inside the source picture (measured from its border pixels)
TILE_BOX = (39, 29, 401, 396)
RADIUS = 0.215  # corner radius as a fraction of the tile size


def tile(size):
    src = Image.open(os.path.join(ASSETS, "linguix-source.png")).convert("RGBA")
    art = src.crop(TILE_BOX).resize((size, size), Image.LANCZOS)

    # anti-aliased rounded mask: draw 4x larger, then shrink
    big = size * 4
    mask = Image.new("L", (big, big), 0)
    ImageDraw.Draw(mask).rounded_rectangle((0, 0, big - 1, big - 1), radius=int(big * RADIUS), fill=255)
    art.putalpha(mask.resize((size, size), Image.LANCZOS))
    return art


def small(size):
    # tiny sizes: a bit more contrast and sharpness so the X still reads in the tray
    img = tile(512).resize((size, size), Image.LANCZOS)
    rgb = img.convert("RGB")
    rgb = ImageEnhance.Contrast(rgb).enhance(1.25)
    rgb = ImageEnhance.Brightness(rgb).enhance(1.12)
    rgb = rgb.filter(ImageFilter.UnsharpMask(radius=0.8, percent=80, threshold=1))
    rgb.putalpha(img.getchannel("A"))
    return rgb


def png_bytes(img):
    buf = io.BytesIO()
    img.save(buf, "PNG", optimize=True)
    return buf.getvalue()


def dib_bytes(img):
    """Classic 32-bit icon bitmap (readable by every program, unlike PNG frames)."""
    w, h = img.size
    px = img.convert("RGBA").transpose(Image.FLIP_TOP_BOTTOM).tobytes("raw", "BGRA")
    header = struct.pack("<IiiHHIIiiII", 40, w, h * 2, 1, 32, 0, len(px), 0, 0, 0, 0)
    mask_row = ((w + 31) // 32) * 4  # 1-bit AND mask, all zero: alpha channel decides
    return header + px + b"\0" * (mask_row * h)


def main():
    tile(512).save(os.path.join(ASSETS, "linguix.png"), optimize=True)
    tile(512).resize((128, 128), Image.LANCZOS).save(os.path.join(ASSETS, "linguix-128.png"), optimize=True)

    sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
    images = []
    for s in sizes:
        img = small(s) if s <= 32 else tile(512).resize((s, s), Image.LANCZOS)
        images.append(png_bytes(img) if s >= 128 else dib_bytes(img))

    # .ico: bitmaps for normal sizes, PNG for the large ones (smaller file)
    with open(os.path.join(ASSETS, "linguix.ico"), "wb") as f:
        f.write(struct.pack("<HHH", 0, 1, len(sizes)))
        offset = 6 + 16 * len(sizes)
        for s, data in zip(sizes, images):
            dim = 0 if s >= 256 else s
            f.write(struct.pack("<BBBBHHII", dim, dim, 0, 0, 1, 32, len(data), offset))
            offset += len(data)
        for data in images:
            f.write(data)
    print("icon files written to", ASSETS)


if __name__ == "__main__":
    main()
