# Draws logo.svg and ../IdleTray.ico. Run: uv run --no-project --with resvg-py --with pillow python logo/make.py
import io, pathlib, resvg_py
from PIL import Image
here = pathlib.Path(__file__).parent
BODY, FACE, PIN = '#34D399', '#0F172A', '#94A3B8'

def svg(view, pins, body, eyes, mouth, width):
    rects = ''.join(f'<rect x="{x}" y="{y}" width="{w}" height="{h}" rx="{r}" fill="{PIN}"/>' for x, y, w, h, r in pins)
    x, y, w, h, r = body
    line = f'fill="none" stroke="{FACE}" stroke-width="{width}" stroke-linecap="round" stroke-linejoin="round"'
    return (f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {view} {view}">{rects}'
            f'<rect x="{x}" y="{y}" width="{w}" height="{h}" rx="{r}" fill="{BODY}"/>'
            f'<path d="{eyes}" {line}/><path d="{mouth}" {line}/></svg>')

full = svg(64, [(x, 2, 8, 60, 2.5) for x in (13, 28, 43)], (2, 7, 60, 50, 12),
           'M11 27Q19 37 27 27M37 27Q45 37 53 27', 'M27 45H37', 5.5)
# Shrinking the full drawing blurs the face, so small sizes have their own, lined up with the pixels.
s24 = svg(24, [(x, 0, 3, 24, 1) for x in (5, 10.5, 16)], (0, 2, 24, 20, 5),
          'M4 10Q7 14 10 10M14 10Q17 14 20 10', 'M10.5 17H13.5', 2.2)
s16 = ('<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 16 16">'
       + ''.join(f'<rect x="{x}" width="2" height="16" fill="{PIN}"/>' for x in (3, 7, 11))
       + f'<rect y="1" width="16" height="14" rx="3.5" fill="{BODY}"/>'
       + ''.join(f'<rect x="{x}" y="{y}" width="{w}" height="1" fill="{FACE}"/>' for x, y, w in
                 ((2, 6, 1), (5, 6, 1), (2, 7, 4), (3, 8, 2), (10, 6, 1), (13, 6, 1), (10, 7, 4), (11, 8, 2), (6, 11, 4)))
       + '</svg>')

def png(size):
    art = s16 if size == 16 else s24 if size < 32 else full
    return Image.open(io.BytesIO(bytes(resvg_py.svg_to_bytes(svg_string=art, width=size, height=size)))).convert('RGBA')

if __name__ == '__main__':
    (here / 'logo.svg').write_text(full + '\n', encoding='utf-8', newline='\n')
    sizes = [256, 128, 64, 48, 40, 32, 24, 20, 16]
    images = [png(s) for s in sizes]
    images[0].save(here.parent / 'IdleTray.ico', sizes=[(s, s) for s in sizes], append_images=images[1:])
