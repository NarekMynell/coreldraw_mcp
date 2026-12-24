"""Random pages that are cut to size, with all kinds of things that end at the cut, go on past it, or cover one another."""

import io
import math
import zlib

import numpy as np
import pymupdf
from common import pdf
from PIL import Image

PT = 72 / 25.4  # points a mm
FINE = 20  # dots a mm, as pages are drawn to be judged
BLEED = 3.0

RGB = [(0.9, 0.1, 0.1), (0.1, 0.6, 0.2), (0.1, 0.2, 0.8), (1, 0.9, 0), (0, 0, 0), (0.5, 0.2, 0.6)]
CMYK = [(1, 0, 0, 0), (0, 1, 0, 0), (0, 0, 1, 0), (0, 0, 0, 1), (1, 1, 0, 0), (0, 1, 1, 0)]
GRAY = [0, 0.4]
WHITE = [("rgb", (1, 1, 1)), ("cmyk", (0, 0, 0, 0)), ("gray", (1,))]
# How far past the cut something ends, mm: most often at it, or at the bleed's edge.
DEPTHS = [0, 0, 0, 0, -0.3, -0.2, 0.1, 0.2, 0.3, 0.45, 0.8, 1.5, 2, 2.6, 3, 3, 3, 3, 3.5, 4, 5, 8]
SPACES = {"rgb": "RGB", "cmyk": "CMYK", "gray": "Gray"}


class Scene:
    """A page of so many mm with its things, all of it told by one row of random numbers."""

    def __init__(self, rnd):
        self.rnd = rnd

        def step(low, high):
            return round(rnd.uniform(low, high) * FINE) / FINE

        self.w, self.h = step(40, 120), step(40, 120)
        self.off = step(3.2, 12), step(3.2, 12)  # from the sheet's corner to the page's
        self.more = step(3.2, 12), step(3.2, 12)
        self.turn = rnd.choice([0, 0, 0, 90, 180, 270])
        self.odd = rnd.random() < 0.4  # it has things whose colour nobody can tell
        self.bleed = rnd.random() < 0.85
        self.parts = [self.thing(0) for _ in range(rnd.randint(2, 12))]

    @property
    def sheet(self):
        return self.w + self.off[0] + self.more[0], self.h + self.off[1] + self.more[1]

    def colour(self, white=0.18):
        rnd = self.rnd
        if rnd.random() < white:
            return rnd.choice(WHITE)
        kind = rnd.random()
        if self.odd and kind < 0.12:
            return "spot", (rnd.choice([1, 2]), rnd.choice([1, 1, 0.6]))
        if kind < 0.45:
            return "rgb", rnd.choice(RGB)
        if kind < 0.85:
            return "cmyk", rnd.choice(CMYK)
        return "gray", (rnd.choice(GRAY),)

    def depth(self):
        return self.rnd.choice([*DEPTHS, self.rnd.uniform(-1, 3), self.rnd.uniform(-1, 3)])

    def side(self):
        """The way from (along a side, past it) to the page, how long that side is, and how far the other one is."""
        w, h = self.w, self.h
        ways = [
            (lambda along, past: (-past, along), h, w),
            (lambda along, past: (w + past, along), h, w),
            (lambda along, past: (along, -past), w, h),
            (lambda along, past: (along, h + past), w, h),
        ]
        return ways[self.rnd.randrange(4)]

    def corners(self):
        """The corners of a rectangle at a side of the page, straight or turned a little."""
        rnd = self.rnd
        at, long, deep = self.side()
        low = rnd.choice([-self.depth(), rnd.uniform(0, long * 0.8)])
        high = rnd.choice([long + self.depth(), rnd.uniform(low + 1, long)]) if low < long - 2 else long + 3
        out, into = self.depth(), -rnd.choice([rnd.uniform(0.2, 3), rnd.uniform(3, deep), deep + self.depth()])
        if into >= out - 0.1:
            into = out - rnd.uniform(0.1, 5)
        box = [(low, out), (high, out), (high, into), (low, into)]
        if rnd.random() < 0.3:
            angle = math.radians(rnd.choice([1, 2, 5, 10, 15, 30, 45, 60, rnd.uniform(0, 90)]) * rnd.choice([1, -1]))
            c, s, x, y = math.cos(angle), math.sin(angle), (low + high) / 2, out
            box = [(x + (a - x) * c - (b - y) * s, y + (a - x) * s + (b - y) * c) for a, b in box]
        return [at(*one) for one in box]

    def outline(self):
        """Contours, and whether what lies in two of them is out of it."""
        rnd = self.rnd
        kind = rnd.random()
        if kind < 0.5:
            return polygon(self.corners()), rnd.random() < 0.3
        if kind < 0.62:
            bent = [(x + rnd.uniform(-8, 8), y + rnd.uniform(-8, 8)) for x, y in self.corners()]
            return polygon(bent), rnd.random() < 0.3
        at, long, _ = self.side()
        wide, high = rnd.uniform(1, 40), rnd.uniform(1, 40)
        x, y = at(rnd.uniform(0, long), self.depth() - rnd.choice([wide, high, rnd.uniform(0, 40)]))
        bow = ellipse(x, y, wide, high, rnd.random() < 0.5)
        if kind < 0.85:
            return bow, rnd.random() < 0.3
        part = rnd.uniform(0.2, 0.95)
        return bow + ellipse(x, y, wide * part, high * part, rnd.random() < 0.5), rnd.random() < 0.5

    def frame(self):
        return (polygon(self.corners()), False) if self.rnd.random() < 0.3 else self.outline()

    def thing(self, depth):
        rnd = self.rnd
        made = {
            "frames": [self.frame() for _ in range(rnd.choice([0, 0, 0, 0, 1, 1, 2]))],
            "alpha": rnd.choice([1, 1, 1, 1, 1, 1, 0.5, 0.7]),
            "blend": rnd.choice(["Normal"] * 9 + ["Multiply"]),
        }
        kind = rnd.random()
        if kind < 0.52:
            made.update(kind="fill", outline=self.outline(), colour=self.colour())
        elif kind < 0.7:
            width, cap, join = rnd.choice([0.1, 0.2, 0.5, 1, 2, 5, 8]), rnd.randrange(3), rnd.randrange(3)
            made.update(kind="line", width=width, cap=cap, join=join, colour=self.colour())
            closed = rnd.random() < 0.5
            made["outline"] = [one for one in self.outline()[0] if closed or one[0] != "h"], False
            if rnd.random() < 0.35:
                made["fill"], made["fill alpha"] = self.colour(), rnd.choice([1, 1, 0.5, made["alpha"]])
        elif kind < 0.88 or depth > 1:
            made.update(kind="picture", **self.picture())
        elif kind < 0.93 and self.odd:
            outline, colours = self.outline(), (rnd.choice(RGB), rnd.choice(RGB))
            made.update(kind="shade", outline=outline, colours=colours, axis=[rnd.uniform(0, 60) for _ in range(4)])
        else:
            made.update(kind="form", parts=[self.thing(depth + 1) for _ in range(rnd.randint(1, 4))], blend="Normal")
            made["group"], made["isolated"], made["knocks"] = rnd.random() < 0.5, rnd.random() < 0.6, rnd.random() < 0.2
            if not made["group"]:
                made["alpha"] = 1
        return made

    def picture(self):
        rnd = self.rnd
        across, down = rnd.randint(1, 10), rnd.randint(1, 10)
        space = rnd.choice(["rgb", "rgb", "cmyk", "gray", "stencil"])
        corners = self.corners()
        if rnd.random() < 0.5:
            corners = corners[1:] + corners[:1]
        (x0, y0), (x1, y1), _, (x3, y3) = corners
        colours = {
            "rgb": [*RGB, (1, 1, 1)],
            "cmyk": [*CMYK, (0, 0, 0, 0)],
            "gray": [(0,), (0.4,), (1,)],
            "stencil": [(0,), (1,)],
        }[space]
        blocks = [[rnd.choice(colours) for _ in range(across)] for _ in range(down)]
        mask = None
        if space != "stencil" and rnd.random() < 0.3:
            mask = [[rnd.choice([0, 1, 1, 0.5]) for _ in range(rnd.randint(1, 5))]]
        at = x1 - x0, y1 - y0, x3 - x0, y3 - y0, x0, y0
        return {"space": space, "blocks": blocks, "mask": mask, "at": at, "colour": self.colour(0.05)}


def polygon(points):
    return [("m", [points[0]])] + [("l", [one]) for one in points[1:]] + [("h", [])]


def ellipse(x, y, wide, high, back):
    k = 0.5522847498
    # fmt: off
    points = [(1, 0), (1, k), (k, 1), (0, 1), (-k, 1), (-1, k), (-1, 0), (-1, -k), (-k, -1), (0, -1), (k, -1), (1, -k), (1, 0)]
    # fmt: on
    points = [(x + a * wide, y + b * high) for a, b in (points[::-1] if back else points)]
    return [("m", points[:1])] + [("c", points[i : i + 3]) for i in (1, 4, 7, 10)] + [("h", [])]


def said(*numbers):
    return " ".join(f"{one:.5f}".rstrip("0").rstrip(".") if one else "0" for one in numbers)


def path(outline):
    return " ".join((said(*[v for point in points for v in point]) + " " + word).strip() for word, points in outline)


class Pdf:
    """
    A file with that page. `judged`: as what is really there is judged by, with finer pictures and without what is for a
    plotter; `apart`: each picture, shade and named ink in a colour of its own, to see what goes on.
    """

    def __init__(self, scene, apart=False, judged=False):
        self.scene, self.apart, self.judged = scene, apart, judged
        self.objects = [b"", b""]
        self.colours = 0
        used = {}
        words = [f"q {said(PT, 0, 0, PT, 0, 0)} cm {said(1, 0, 0, 1, *scene.off)} cm"]
        for part in scene.parts:
            self.draw(part, words, used)
        self.page(self.stream("", "\n".join([*words, "Q"]).encode()), self.resources(used), scene.bleed)

    def page(self, content, resources, has_bleed=True):
        scene = self.scene
        x, y = scene.off
        cut = [x, y, x + scene.w, y + scene.h]
        bleed = [cut[0] - BLEED, cut[1] - BLEED, cut[2] + BLEED, cut[3] + BLEED]

        def box(name, sides):
            return f"/{name} [{said(*[one * PT for one in sides])}] "

        boxes = box("MediaBox", [0, 0, *scene.sheet]) + box("TrimBox", cut) + (box("BleedBox", bleed) if has_bleed else "")
        page = self.add(
            f"<< /Type /Page /Parent 2 0 R {boxes}/Rotate {scene.turn} /Contents {content} 0 R /Resources {resources} >>".encode()
        )
        self.objects[0] = b"<< /Type /Catalog /Pages 2 0 R >>"
        self.objects[1] = b"<< /Type /Pages /Count 1 /Kids [%d 0 R] >>" % page

    def add(self, body):
        self.objects.append(body)
        return len(self.objects)

    def stream(self, words, data, packed=False):
        if not packed:
            words, data = words + " /Filter /FlateDecode", zlib.compress(data, 1)
        return self.add(f"<< {words} /Length {len(data)} >>\nstream\n".encode() + data + b"\nendstream")

    @staticmethod
    def resources(used):
        def named(kind):
            return " ".join(f"/{name} {value}" for name, value in used[kind].items())

        return "<< " + " ".join(f"/{kind} << {named(kind)} >>" for kind in used) + " >>"

    def bytes(self):
        return pdf(self.objects)

    def own(self):
        """A colour nothing else has."""
        self.colours += 1
        k = self.colours
        return 0.03 + 0.09 * (k * 7 % 11), 0.97 - 0.08 * (k * 5 % 12), 0.05 + 0.13 * (k % 7)

    def keep(self, used, kind, value):
        """Names something that is drawn with."""
        name = f"{kind[0]}{len(used.setdefault(kind, {}))}"
        used[kind][name] = value
        return name

    def paint(self, colour, used, line=False):
        kind, parts = colour
        if kind != "spot":
            word = {"rgb": "rg", "cmyk": "k", "gray": "g"}[kind]
            return said(*parts) + " " + (word.upper() if line else word)
        which, tint = parts
        if self.apart:
            full, less = [((0.62, 0.31, 0.02), (0.77, 0.58, 0.41)), ((0.02, 0.44, 0.71), (0.41, 0.66, 0.82))][which - 1]
            return said(*(full if tint == 1 else less)) + (" RG" if line else " rg")
        in_inks = [(0, 0.55, 1, 0), (1, 0.45, 0, 0.1)][which - 1]
        how = f"<< /FunctionType 2 /Domain [0 1] /N 1 /C0 [0 0 0 0] /C1 [{said(*in_inks)}] >>"
        used.setdefault("ColorSpace", {})[f"Ink{which}"] = f"[/Separation /Ink#20{which} /DeviceCMYK {how}]"
        return f"/Ink{which} {'CS' if line else 'cs'} {said(tint)} {'SCN' if line else 'scn'}"

    def draw(self, part, words, used):
        if self.judged and part["kind"] == "line" and part["colour"][0] == "spot" and part["width"] <= 1:
            if "fill" not in part:
                return
            outline = part["outline"][0], False
            part = {**part, "kind": "fill", "colour": part["fill"], "outline": outline, "alpha": part["fill alpha"]}
        words.append("q")
        words += [path(outline) + (" W* n" if odd else " W n") for outline, odd in part["frames"]]
        if part["alpha"] != 1 or part["blend"] != "Normal":
            fill = part.get("fill alpha", part["alpha"])
            how = f"<< /ca {fill} /CA {part['alpha']} /BM /{part['blend']} >>"
            words.append(f"/{self.keep(used, 'ExtGState', how)} gs")
        words.append(getattr(self, part["kind"])(part, used))
        words.append("Q")

    def fill(self, part, used):
        outline, odd = part["outline"]
        return self.paint(part["colour"], used) + " " + path(outline) + (" f*" if odd else " f")

    def line(self, part, used):
        fill = self.paint(part["fill"], used) + " " if "fill" in part else ""
        pen = f"{said(part['width'])} w {part['cap']} J {part['join']} j " + self.paint(part["colour"], used, True)
        return fill + pen + " " + path(part["outline"][0]) + (" B" if fill else " S")

    def shade(self, part, used):
        outline, odd = part["outline"]
        if self.apart:
            return said(*self.own()) + " rg " + path(outline) + (" f*" if odd else " f")
        (one, other), axis = part["colours"], said(*part["axis"])
        between = f"<< /FunctionType 2 /Domain [0 1] /N 1 /C0 [{said(*one)}] /C1 [{said(*other)}] >>"
        shade = f"<< /ShadingType 2 /ColorSpace /DeviceRGB /Coords [{axis}] /Extend [true true] /Function {between} >>"
        return path(outline) + (" W* n" if odd else " W n") + f" /{self.keep(used, 'Shading', shade)} sh"

    def form(self, part, used):
        words, inner = [], {}
        for one in part["parts"]:
            self.draw(one, words, inner)
        how = f"/I {str(part['isolated']).lower()} /K {str(part['knocks']).lower()}"
        group = f"/Group << /S /Transparency {how} /CS /DeviceRGB >>" if part["group"] else ""
        head = f"/Type /XObject /Subtype /Form /BBox [-60 -60 260 260] {group} /Resources {self.resources(inner)}"
        return f"/{self.keep(used, 'XObject', f'{self.stream(head, chr(10).join(words).encode())} 0 R')} Do"

    def picture(self, part, used):
        space, blocks = part["space"], part["blocks"]
        a, b, c, d, _, _ = part["at"]

        def dots(long, cells):
            # Nearly as many as it is drawn with: MuPDF is up to half a dot off where a picture is turned.
            return max(1, min(1500 // cells, round(long / cells * 15))) if self.judged else 16

        across, down = dots(math.hypot(a, b), len(blocks[0])), dots(math.hypot(c, d), len(blocks))
        cells, before = np.array(blocks, float), ""
        if space == "stencil":
            before = said(*self.own()) + " rg " if self.apart else self.paint(part["colour"], used) + " "
        elif self.apart:
            cells, space = np.array([[self.own()] * len(blocks[0])] * len(blocks), float), "rgb"
        cells = np.repeat(np.repeat(cells, down, 0), across, 1)
        if space == "stencil":
            data, how = np.packbits((cells[..., 0] > 0.5).astype(np.uint8), axis=1), "/ImageMask true /BitsPerComponent 1"
        else:
            data, how = (cells * 255).round().astype(np.uint8), f"/ColorSpace /Device{SPACES[space]} /BitsPerComponent 8"
        if part["mask"]:
            mask = np.array(part["mask"], float)
            if self.apart:
                mask = np.ceil(mask)  # how much of it is seen is the picture's own matter too
            mask = np.repeat(np.repeat(mask, 16, 0), dots(math.hypot(a, b), mask.shape[1]), 1)
            how += f" /SMask {self.image(mask, '/ColorSpace /DeviceGray /BitsPerComponent 8', (mask * 255).round().astype(np.uint8))} 0 R"
        name = self.keep(used, "XObject", f"{self.image(cells, how, data)} 0 R")
        return f"{before}{said(*part['at'])} cm /{name} Do"

    def image(self, dots, how, data):
        size = f"/Width {dots.shape[1]} /Height {dots.shape[0]}"
        return self.stream(f"/Type /XObject /Subtype /Image {size} {how}", data.tobytes())


class Flat(Pdf):
    """A file with the whole page made one picture, as some programs write it; `square`: how many mm 8 of its dots are."""

    def __init__(self, scene, rnd):
        self.scene, self.objects = scene, [b"", b""]
        dpi = rnd.choice([72, 96, 150, 150, 200, 300, 300, 300, 400, 600])
        self.square = 8 * 25.4 / dpi
        turn, scene.turn = scene.turn, 0
        with pymupdf.open("pdf", Pdf(scene).bytes()) as drawn:
            pymupdf.TOOLS.set_aa_level(8)
            shown = drawn[0].get_pixmap(dpi=dpi, colorspace=pymupdf.csRGB, alpha=False)
            pymupdf.TOOLS.set_aa_level(0)
        scene.turn = turn
        picture = Image.frombytes("RGB", (shown.width, shown.height), shown.samples)
        way = rnd.choice(["Flate", "JPEG", "JPEG", "gray", "cmyk"])
        self.how = f"{dpi} dpi, {way}"
        space, packed = {"gray": "gray", "cmyk": "cmyk"}.get(way, "rgb"), "/FlateDecode"
        if way == "JPEG":
            whole = io.BytesIO()
            quality, coarser, steps = rnd.choice([75, 85, 92, 98]), rnd.choice([0, 1, 2]), rnd.random() < 0.3
            picture.save(whole, "JPEG", quality=quality, subsampling=coarser, progressive=steps)
            data, packed = whole.getvalue(), "/DCTDecode"
        else:
            data = zlib.compress(picture.convert({"gray": "L", "cmyk": "CMYK", "rgb": "RGB"}[space]).tobytes(), 1)
        # As large as its dots make it: a hair more than the page.
        wide, high = shown.width * 72 / dpi, shown.height * 72 / dpi
        size = f"/Width {shown.width} /Height {shown.height} /ColorSpace /Device{SPACES[space]} /BitsPerComponent 8"
        photo = self.stream(f"/Type /XObject /Subtype /Image {size} /Filter {packed}", data, packed=True)
        content = self.stream("", f"q {said(wide)} 0 0 {said(high)} 0 {said(scene.sheet[1] * PT - high)} cm /P Do Q".encode())
        self.page(content, f"<< /XObject << /P {photo} 0 R >> >>")
