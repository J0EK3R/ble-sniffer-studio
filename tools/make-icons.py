"""Generates the PNG and ICO files of the app icon from the SVG sources in assets/icon.

Only needed after a change of the drawings: the generated files are committed, the normal build never runs this script.

    python tools/make-icons.py

Needs Pillow and Playwright with Chromium (pip install pillow playwright; playwright install chromium).

Sources   assets/icon/icon.svg        full drawing, 48 px and larger
          assets/icon/icon-small.svg  simplified drawing, up to 40 px (also the browser's favicon.svg)
Results   assets/icon/icon.ico        all sizes, for the Windows executables and as favicon.ico
          assets/icon/icon-128.png    logo of the README
"""

import io
import re
import struct
from pathlib import Path

from PIL import Image
from playwright.sync_api import sync_playwright

ICON_DIR = Path(__file__).resolve().parent.parent / "assets" / "icon"
# sizes Windows asks for: 16-24 title bar and lists, 24-48 taskbar at 100-200 %, 48-256 Explorer
SIZES = (16, 20, 24, 32, 40, 48, 64, 128, 256)
# largest size that uses the simplified drawing
SMALL_MAX = 40
# The pulse of the simplified drawing lies on the 16 px grid, so it is sharp at 16 and 32 px. The sizes in between get
# their own pulse in whole device pixels: size -> (path in pixels, line width in pixels).
PULSES = {
    20: ("M4.5 10.5h2v-5h3v5h2", 1),
    24: ("M5 13h3v-6h4v6h3", 2),
    40: ("M9 20.5h4.5v-9h6v9h4.5", 3),
}
# size of the README logo (shown at half of it, so it stays sharp on high-resolution screens)
README_SIZE = 128


def render(page, size: int) -> bytes:
    """Renders the drawing that belongs to `size` and returns it as an optimised PNG with transparency."""
    svg = (ICON_DIR / ("icon-small.svg" if size <= SMALL_MAX else "icon.svg")).read_text(encoding="utf-8")
    if size in PULSES:
        path, width = PULSES[size]
        fitted = f'<path transform="scale({16 / size})" d="{path}" fill="none" stroke="#fbbf24" stroke-width="{width}"/>'
        svg, count = re.subn(r'<path id="pulse"[^>]*/>', fitted, svg)
        assert count == 1, "icon-small.svg has no path with id=pulse"
    page.set_viewport_size({"width": size, "height": size})
    page.set_content(f"<style>body{{margin:0}}svg{{display:block;width:{size}px;height:{size}px}}</style>{svg}")
    shot = page.screenshot(omit_background=True)  # transparent outside the rounded tile
    out = io.BytesIO()
    Image.open(io.BytesIO(shot)).convert("RGBA").save(out, "PNG", optimize=True)
    return out.getvalue()


def dib(png: bytes) -> bytes:
    """Converts a PNG to the classic 32 bit bitmap of an ICO entry (header, BGRA bottom-up, 1 bit mask)."""
    image = Image.open(io.BytesIO(png))
    width, height = image.size
    pixels = image.transpose(Image.Transpose.FLIP_TOP_BOTTOM).tobytes("raw", "BGRA")
    # the height counts twice because colour and mask bitmap follow each other
    header = struct.pack("<IiiHHIIiiII", 40, width, height * 2, 1, 32, 0, len(pixels), 0, 0, 0, 0)
    # the mask is all zero (the alpha channel decides); its rows are padded to 4 bytes
    return header + pixels + bytes((width + 31) // 32 * 4 * height)


def write_ico(path: Path, pngs: dict[int, bytes]) -> None:
    """Writes the ICO: classic bitmaps up to 48 px (understood by every reader), PNG above (small file)."""
    blobs = {size: dib(png) if size <= 48 else png for size, png in pngs.items()}
    directory, offset = b"", 6 + 16 * len(blobs)
    for size, blob in blobs.items():
        # width and height are one byte each, 256 is written as 0
        directory += struct.pack("<BBBBHHII", size % 256, size % 256, 0, 0, 1, 32, len(blob), offset)
        offset += len(blob)
    path.write_bytes(struct.pack("<HHH", 0, 1, len(blobs)) + directory + b"".join(blobs.values()))


def main() -> None:
    """Renders all sizes and writes the committed files."""
    with sync_playwright() as playwright:
        browser = playwright.chromium.launch()
        page = browser.new_page()
        pngs = {size: render(page, size) for size in SIZES}
        browser.close()
    write_ico(ICON_DIR / "icon.ico", pngs)
    (ICON_DIR / f"icon-{README_SIZE}.png").write_bytes(pngs[README_SIZE])


if __name__ == "__main__":
    main()
