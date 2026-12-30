#!/usr/bin/env python3
"""Builds the annotated images of docs/GUIDE.md from raw in-game captures.

    tools/annotate-guide.py <raw-dir> [<out-dir> [<overview.jpg>]]

It also writes the one-picture "how it works" overview for the mod page (default
docs/screenshots/02_how_it_works.jpg). <raw-dir> holds the AutoTest story captures (autotest.json "showcaseStory" + "storyGuide"; file names
"<runid>_storyNN_<name>.png", 1920 x 1080). <out-dir> defaults to docs/guide. Each image below names the capture
it starts from, a crop (in capture pixels), and its annotations (also in capture pixels): numbered badges,
highlight boxes, arrows and labels. The crop is scaled to WIDTH pixels wide; the annotations are drawn after the
scaling, so text stays sharp. Needs Pillow.
"""
import glob
import math
import os
import sys

from PIL import Image, ImageDraw, ImageFont

WIDTH = 1600
ACCENT = (245, 166, 35)  # badges, boxes, arrows
OUTLINE = (20, 22, 26)
WHITE = (255, 255, 255)
LABEL_BG = (16, 20, 28, 215)

FONT_DIRS = ["/usr/share/fonts/noto", "/usr/share/fonts/TTF", "/usr/share/fonts/truetype/dejavu"]


def font(bold, size):
    names = ["NotoSans-Bold.ttf", "DejaVuSans-Bold.ttf"] if bold else ["NotoSans-Medium.ttf", "NotoSans-Regular.ttf", "DejaVuSans.ttf"]
    for d in FONT_DIRS:
        for n in names:
            p = os.path.join(d, n)
            if os.path.exists(p):
                return ImageFont.truetype(p, size)
    return ImageFont.load_default()


class Canvas:
    """A crop of a capture scaled to WIDTH; draw calls take capture coordinates."""

    def __init__(self, path, crop, width=WIDTH):
        src = Image.open(path).convert("RGB")
        self.crop = crop or (0, 0, src.width, src.height)
        x0, y0, x1, y1 = self.crop
        self.k = width / (x1 - x0)
        img = src.crop(self.crop).resize((width, round((y1 - y0) * self.k)), Image.LANCZOS)
        self.img = img.convert("RGBA")
        self.over = Image.new("RGBA", self.img.size, (0, 0, 0, 0))
        self.d = ImageDraw.Draw(self.over)
        self.s = max(1.0, WIDTH / 1600)  # stroke scale

    def p(self, x, y):
        return ((x - self.crop[0]) * self.k, (y - self.crop[1]) * self.k)

    def box(self, x0, y0, x1, y1, r=10):
        a, b = self.p(x0, y0), self.p(x1, y1)
        self.d.rounded_rectangle([a[0] - 3, a[1] - 3, b[0] + 3, b[1] + 3], radius=r + 3, outline=OUTLINE + (255,), width=8)
        self.d.rounded_rectangle([a[0], a[1], b[0], b[1]], radius=r, outline=ACCENT + (255,), width=4)

    def arrow(self, x0, y0, x1, y1):
        (ax, ay), (bx, by) = self.p(x0, y0), self.p(x1, y1)
        ang = math.atan2(by - ay, bx - ax)
        head, half = 26, 15
        # shaft stops at the head's base
        sx, sy = bx - math.cos(ang) * head * 0.8, by - math.sin(ang) * head * 0.8
        tri = [(bx, by),
               (bx - head * math.cos(ang) + half * math.sin(ang), by - head * math.sin(ang) - half * math.cos(ang)),
               (bx - head * math.cos(ang) - half * math.sin(ang), by - head * math.sin(ang) + half * math.cos(ang))]
        self.d.line([(ax, ay), (sx, sy)], fill=OUTLINE + (255,), width=12)
        self.d.polygon(tri, fill=OUTLINE + (255,), outline=OUTLINE + (255,), width=6)
        self.d.line([(ax, ay), (sx, sy)], fill=ACCENT + (255,), width=6)
        self.d.polygon(tri, fill=ACCENT + (255,))

    def _badge_px(self, n, cx, cy, r):
        self.d.ellipse([cx - r - 3, cy - r - 3, cx + r + 3, cy + r + 3], fill=OUTLINE + (255,))
        self.d.ellipse([cx - r, cy - r, cx + r, cy + r], fill=ACCENT + (255,), outline=WHITE + (255,), width=3)
        f = font(True, 30 if len(str(n)) < 2 else 26)
        self.d.text((cx, cy + 1), str(n), font=f, fill=WHITE + (255,), anchor="mm", stroke_width=2, stroke_fill=OUTLINE + (255,))

    @staticmethod
    def _radius(n):
        return 24 if len(str(n)) < 2 else 29

    def badge(self, n, x, y):
        """Numbered badge on its own: the guide step ("3") or a sub-step ("4a")."""
        cx, cy = self.p(x, y)
        self._badge_px(n, cx, cy, self._radius(n))

    def label(self, text, x, y, anchor="lt", size=26, badge=None):
        """Label box; (x, y) in capture pixels is the corner/edge named by anchor (l/m/r + t/m/b). `badge`: a step
        number drawn at the box's left."""
        f = font(False, size)
        lines = text.split("\n")
        pad, gap = 14, 6
        r = self._radius(badge) if badge is not None else 0
        lead = 2 * r + 14 if badge is not None else 0
        widths = [self.d.textbbox((0, 0), ln, font=f)[2] for ln in lines]
        lh = size + gap
        w = max(widths) + pad * 2 + lead
        h = max(lh * len(lines) - gap + pad * 2 + 4, 2 * r + 16)
        px, py = self.p(x, y)
        bx = px - (w / 2 if anchor[0] == "m" else w if anchor[0] == "r" else 0)
        by = py - (h / 2 if anchor[1] == "m" else h if anchor[1] == "b" else 0)
        bx = min(max(4, bx), self.img.width - w - 4)
        by = min(max(4, by), self.img.height - h - 4)
        self.d.rounded_rectangle([bx, by, bx + w, by + h], radius=10, fill=LABEL_BG, outline=ACCENT + (255,), width=2)
        ty = by + (h - (lh * len(lines) - gap)) / 2 - 3
        for i, ln in enumerate(lines):
            self.d.text((bx + pad + lead, ty + i * lh), ln, font=f, fill=WHITE + (255,))
        if badge is not None:
            self._badge_px(badge, bx + pad + r - 2, by + h / 2, r)

    def inset(self, path, crop, x, y, width):
        """Pastes a crop of another capture at (x, y) (capture pixels of this canvas), `width` capture pixels wide,
        with an accent frame."""
        src = Image.open(path).convert("RGB").crop(crop)
        w = round(width * self.k)
        h = round(src.height * w / src.width)
        px, py = self.p(x, y)
        px, py = round(px), round(py)
        self.img.paste(src.resize((w, h), Image.LANCZOS).convert("RGBA"), (px, py))
        self.d.rectangle([px - 4, py - 4, px + w + 3, py + h + 3], outline=OUTLINE + (255,), width=3)
        self.d.rectangle([px - 2, py - 2, px + w + 1, py + h + 1], outline=ACCENT + (255,), width=3)

    def flat(self):
        return Image.alpha_composite(self.img, self.over).convert("RGB")

    def save(self, path):
        out = self.flat()
        save_png(out, path)
        print(f"{path}: {out.width}x{out.height}")


def save_png(img, path):
    """256-colour PNG (median cut + dithering): about a third of the full-colour size, and the game UI survives it."""
    img.quantize(colors=256, method=Image.Quantize.MEDIANCUT, dither=Image.Dither.FLOYDSTEINBERG).save(path, optimize=True)


def find(raw, name):
    hits = sorted(glob.glob(os.path.join(raw, f"*_story*_{name}.png")))
    if not hits:
        raise SystemExit(f"no capture '*_story*_{name}.png' in {raw}")
    return hits[-1]


# ---------------------------------------------------------------------------------------------------------- images
# Capture names (the story's shot names): picker, placing, editor_grid, editor_settings, guide_style_dropdown,
# guide_more_options, under_construction, built, infopanel, guide_color_tab, guide_place_existing, guide_library,
# guide_place_design. All coordinates below are capture pixels (1920 x 1080).

FULL = (0, 100, 1920, 1080)       # without the top toolbar (other mods' buttons)
EDITOR = (0, 100, 1400, 920)      # the Architecte panel and the plot beside it


def build_all(raw, out):
    f = lambda name: find(raw, name)

    def save(c, name):
        c.save(os.path.join(out, name + ".png"))

    # 1. Zones menu -> Architecte tab
    c = Canvas(f("picker"), FULL)
    c.box(658, 984, 698, 1024, r=8)
    c.label("Open the Zones menu", 715, 930, "lm", badge="1a")
    c.arrow(712, 945, 690, 980)
    c.box(1212, 774, 1258, 812, r=8)
    c.label("Pick the Architecte tab", 1300, 720, "lm", badge="1b")
    c.arrow(1298, 735, 1250, 772)
    c.arrow(560, 520, 452, 400)
    c.label("The plot size picker opens", 470, 540, "lt")
    save(c, "01_open_architecte_tab")

    # 2. Pick a size
    c = Canvas(f("picker"), (0, 105, 1180, 760))
    c.box(34, 370, 232, 518, r=6)
    c.label("Hover from the corner at the road,\nclick to pick the plot size", 470, 360, "lt", badge=2)
    c.arrow(468, 400, 240, 440)
    c.box(140, 558, 322, 586, r=6)
    c.label("Plot size: up to 16 × 12 cells, 8 m each", 470, 650, "lm")
    c.arrow(468, 650, 328, 580)
    c.label("Road side: the front of the plot", 470, 540, "lm")
    c.arrow(468, 540, 428, 540)
    save(c, "02_pick_plot_size")

    # 3. Place the plot
    c = Canvas(f("placing"), (0, 100, 1640, 990))
    c.box(30, 210, 430, 516, r=8)
    c.label("The size grid stays open:\nclick another size to switch", 470, 290, "lt", badge="3a")
    c.arrow(468, 330, 436, 360)
    c.box(22, 644, 304, 688, r=6)
    c.label("Ctrl + scroll: deeper / shallower\nAlt + scroll: wider / narrower", 470, 700, "lt", badge="3b")
    c.arrow(468, 725, 310, 676)
    c.label("Click to place along a road (it snaps).\nRight-click rotates.", 1300, 860, "mt", badge="3c")
    c.arrow(1300, 856, 1280, 700)
    save(c, "03_place_plot")

    # 4. Paint the layout (labels on the right; arrows pass above / below the preview drawing)
    c = Canvas(f("editor_grid"), EDITOR)
    c.box(16, 296, 284, 330, r=6)
    c.label("Brushes: building, walkway, road, parking,\ncourtyard, garden, plaza, auto (eraser)", 680, 196, "lt", badge="4a")
    c.arrow(678, 240, 290, 300)
    c.box(18, 336, 310, 572, r=6)
    c.label("Paint cells (drag); right-click clears", 680, 546, "lm", badge="4b")
    c.arrow(678, 546, 316, 546)
    c.box(18, 576, 106, 608, r=6)
    c.label("Or let Auto layout fill the plot", 680, 612, "lm")
    c.arrow(678, 604, 112, 594)
    c.box(320, 298, 616, 528, r=6)
    c.label("Live preview: floors, height and\njobs or homes per level", 680, 420, "lm")
    c.arrow(678, 420, 622, 420)
    save(c, "04_paint_layout")

    # 5a. Style (and the brick colour)
    c = Canvas(f("guide_style_dropdown"), EDITOR)
    c.box(90, 594, 322, 772, r=6)
    c.label("Style: Vanilla, Metro podium, Metro terrace,\nBrick (historic), Glass (contemporary)", 680, 700, "lt", badge="5a")
    c.arrow(678, 730, 328, 720)
    c.box(402, 592, 636, 624, r=6)
    c.label("Brick colour: auto, red, brown or dark", 680, 590, "lm")
    c.arrow(678, 594, 642, 606)
    save(c, "05_style")

    # 5b. Floors
    c = Canvas(f("editor_settings"), EDITOR)
    c.box(14, 630, 614, 686, r=6)
    c.label("Floors: Min is used at level 1, Max at level 5", 680, 600, "lm", badge="5b")
    c.arrow(678, 610, 620, 648)
    c.label("Floors at each level (L1 … L5)", 680, 690, "lm")
    c.arrow(678, 690, 170, 680)
    save(c, "06_floors")

    # 5b. More options: growth and colours
    c = Canvas(f("guide_more_options"), EDITOR)
    c.box(22, 292, 142, 316, r=6)
    c.label("Open More options", 680, 240, "lm", badge="5c")
    c.arrow(678, 248, 148, 300)
    c.box(24, 352, 630, 384, r=6)
    c.label("Growth: only where you build it,\nor also grow naturally in matching zones", 680, 335, "lt")
    c.arrow(678, 368, 636, 368)
    c.box(24, 426, 630, 556, r=6)
    c.label("Colours: variety between copies (off, subtle,\nvaried), and wall, trim and roof colours", 680, 455, "lt", badge="5d")
    c.arrow(678, 490, 636, 490)
    c.box(26, 624, 630, 776, r=6)
    c.label("Each level's floors, height and jobs", 680, 700, "lm")
    c.arrow(678, 700, 636, 700)
    save(c, "07_more_options_colours")

    # 6a. Build
    c = Canvas(f("editor_settings"), EDITOR)
    c.box(522, 848, 642, 896, r=8)
    c.label("Press Build: the building replaces the plot", 680, 872, "lm", badge=6)
    c.arrow(678, 872, 648, 872)
    save(c, "08_press_build")

    # 6b. Construction -> finished
    half = Canvas(f("under_construction"), (700, 230, 1900, 960), width=WIDTH // 2)
    half.label("A construction site first…", 760, 260, "lt")
    full = Canvas(f("built"), (700, 230, 1900, 960), width=WIDTH // 2)
    full.label("…then your building. It grows from level 1 to 5", 760, 260, "lt")
    a, b = half.flat(), full.flat()
    pair = Image.new("RGB", (WIDTH, a.height), OUTLINE)
    pair.paste(a, (0, 0))
    pair.paste(b, (WIDTH - b.width, 0))
    ImageDraw.Draw(pair).rectangle([WIDTH // 2 - 2, 0, WIDTH // 2 + 1, a.height], fill=OUTLINE)
    path = os.path.join(out, "09_construction_and_built.png")
    save_png(pair, path)
    print(f"{path}: {pair.width}x{pair.height}")

    # 7. Info panel
    c = Canvas(f("infopanel"), (0, 55, 1500, 985))
    c.box(12, 290, 408, 318, r=6)
    c.label("Your design, and Edit design to change it\n(saving updates every copy)", 470, 330, "lt", badge=7)
    c.arrow(468, 350, 414, 310)
    c.box(20, 244, 400, 272, r=6)
    c.label("Level 1 to 5, like any growable building", 470, 230, "lm")
    c.arrow(468, 232, 406, 256)
    save(c, "10_info_panel")

    # 8a. Place existing
    c = Canvas(f("guide_place_existing"), (0, 100, 1500, 985))
    c.box(222, 158, 436, 192, r=6)
    c.label("Place existing tab", 680, 235, "lm", badge="8a")
    c.arrow(678, 235, 442, 194)
    c.box(22, 290, 196, 422, r=6)
    c.label("Click a saved design…", 680, 330, "lm")
    c.arrow(678, 330, 202, 350)
    c.inset(f("guide_place_design"), (10, 112, 450, 350), 700, 400, 660)
    c.label("…then place copies along roads:\neach one is built at once", 700, 790, "lt", badge="8b")
    save(c, "11_place_existing")

    # 8b. Library
    c = Canvas(f("guide_library"), (0, 100, 1500, 985))
    c.box(442, 250, 632, 284, r=6)
    c.label("Edit, duplicate or delete a design.\nEditing changes every placed copy.", 680, 250, "lt", badge="8c")
    c.arrow(678, 272, 638, 267)
    c.box(536, 200, 632, 228, r=6)
    c.label("New template: a design to place with Place existing", 680, 170, "lm")
    c.arrow(678, 176, 638, 210)
    save(c, "12_library")

    # 9. Recolour one building
    c = Canvas(f("guide_color_tab"), (0, 55, 1500, 985))
    c.box(74, 116, 124, 158, r=6)
    c.label("The info panel's colour tab", 470, 120, "lm", badge=9)
    c.arrow(468, 125, 130, 137)
    c.box(52, 240, 398, 276, r=6)
    c.label("Wall, trim and roof colour of this one building\n(shown: the Recolor mod; without it, the game's own section)", 470, 250, "lt")
    c.arrow(468, 272, 404, 260)
    save(c, "13_recolor_building")


def build_overview(raw, path):
    """One 1920 x 1080 "how it works" picture for the mod page: six cropped panels in a 2 x 3 flow, numbered."""
    f = lambda name: find(raw, name)
    W, H = 1920, 1080
    img = Image.new("RGB", (W, H), (18, 23, 31))
    d = ImageDraw.Draw(img)
    title = "Design a building in 5 steps"
    d.text((W // 2, 62), title, font=font(True, 64), fill=WHITE, anchor="mm")
    d.rectangle([W // 2 - 120, 118, W // 2 + 120, 122], fill=ACCENT)
    panels = [
        ("picker", (10, 296, 450, 548), "1", "Pick a plot size"),
        ("placing", (880, 330, 1660, 770), "2", "Place it on a road"),
        ("editor_grid", (14, 288, 620, 630), "3", "Paint the layout"),
        ("guide_style_dropdown", (10, 560, 640, 915), "4", "Style, floors, colours"),
        ("under_construction", (820, 250, 1700, 745), "5", "Press Build"),
        ("built", (840, 330, 1580, 746), None, "It grows in your city"),
    ]
    pw, ph, gx = 580, 328, 70
    x0 = (W - (3 * pw + 2 * gx)) // 2
    ys = [168, 168 + ph + 122]
    for i, (cap, crop, n, text) in enumerate(panels):
        col, row = i % 3, i // 3
        x, y = x0 + col * (pw + gx), ys[row]
        src = Image.open(f(cap)).convert("RGB").crop(crop)
        src = src.resize((pw, round(src.height * pw / src.width)), Image.LANCZOS)
        if src.height > ph:  # centre-crop to the panel height
            t = (src.height - ph) // 2
            src = src.crop((0, t, pw, t + ph))
        img.paste(src, (x, y))
        d.rounded_rectangle([x - 4, y - 4, x + pw + 3, y + ph + 3], radius=8, outline=ACCENT, width=4)
        if cap == "placing":  # the resize keys, which the crop leaves out
            chip = "Ctrl / Alt + scroll: resize"
            cf = font(False, 26)
            tw = d.textbbox((0, 0), chip, font=cf)[2]
            d.rounded_rectangle([x + 14, y + ph - 58, x + 40 + tw, y + ph - 14], radius=10, fill=(16, 20, 28), outline=ACCENT, width=2)
            d.text((x + 27, y + ph - 36), chip, font=cf, fill=WHITE, anchor="lm")
        # caption under the panel, with the step badge
        cf = font(True, 38)
        tw = d.textbbox((0, 0), text, font=cf)[2]
        r = 30
        total = tw + (2 * r + 16 if n else 0)
        cx = x + (pw - total) // 2
        cy = y + ph + 46
        if n:
            d.ellipse([cx - 3, cy - r - 3, cx + 2 * r + 3, cy + r + 3], fill=OUTLINE)
            d.ellipse([cx, cy - r, cx + 2 * r, cy + r], fill=ACCENT, outline=WHITE, width=3)
            d.text((cx + r, cy + 1), n, font=font(True, 38), fill=WHITE, anchor="mm", stroke_width=2, stroke_fill=OUTLINE)
            cx += 2 * r + 16
        d.text((cx, cy), text, font=cf, fill=WHITE, anchor="lm")
        # flow arrow to the next panel in the row
        if col < 2:
            ax, ay = x + pw + 14, y + ph // 2
            bx = x + pw + gx - 14
            d.line([(ax, ay), (bx - 18, ay)], fill=OUTLINE, width=16)
            d.line([(ax, ay), (bx - 18, ay)], fill=ACCENT, width=9)
            d.polygon([(bx + 4, ay), (bx - 26, ay - 22), (bx - 26, ay + 22)], fill=OUTLINE)
            d.polygon([(bx, ay), (bx - 22, ay - 17), (bx - 22, ay + 17)], fill=ACCENT)
    img.save(path, quality=90, optimize=True)
    print(f"{path}: {img.width}x{img.height}, {os.path.getsize(path) // 1024} KiB")


def main():
    if len(sys.argv) < 2:
        print(__doc__)
        sys.exit(2)
    raw = sys.argv[1]
    root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
    out = sys.argv[2] if len(sys.argv) > 2 else os.path.join(root, "docs", "guide")
    os.makedirs(out, exist_ok=True)
    build_all(raw, out)
    overview = sys.argv[3] if len(sys.argv) > 3 else os.path.join(root, "docs", "screenshots", "02_how_it_works.jpg")
    build_overview(raw, overview)


if __name__ == "__main__":
    main()
