"""Draws the Forth for .NET icon (three stacked slabs with a prompt).
Run from this folder: python make_icon.py  (needs Pillow). Writes the PNGs and forth.ico here;
copy forth.ico and icon-256.png (as forth-256.png) to src/Forth.Ide/Assets and icon-128.png to editors/vscode/icon.png."""
from PIL import Image, ImageDraw
S = 1024
img = Image.new("RGBA", (S, S), (0, 0, 0, 0))
d = ImageDraw.Draw(img)
# Background: dark rounded square.
d.rounded_rectangle([40, 40, S - 40, S - 40], radius=200, fill=(29, 31, 41, 255))
# A data stack: three slabs, the top one lifted slightly (a value being pushed).
slabs = [((239, 131, 84), 610), ((79, 157, 222), 440), ((242, 193, 78), 250)]
for (r, g, b), y in slabs:
    d.rounded_rectangle([200, y, S - 200, y + 140], radius=40, fill=(r, g, b, 255))
# A small prompt chevron on the top slab.
cx, cy = 290, 320
d.line([(cx, cy - 40), (cx + 50, cy), (cx, cy + 40)], fill=(29, 31, 41, 255), width=34, joint="curve")
img.save("icon-1024.png")
for n in (16, 24, 32, 48, 64, 128, 256, 512):
    img.resize((n, n), Image.LANCZOS).save(f"icon-{n}.png")
img.resize((256, 256), Image.LANCZOS).save("forth.ico", sizes=[(16,16),(24,24),(32,32),(48,48),(64,64),(128,128),(256,256)])
