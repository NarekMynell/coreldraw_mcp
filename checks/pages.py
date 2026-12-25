"""Random pages that are cut to size, with all kinds of things that end at the cut, go on past it, or cover one another."""

import io
import math
import struct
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
# The colours of gradients: no black between inks, which every program mixes in its own way.
SHADES = {
    "rgb": [*RGB, (1, 1, 1)],
    "cmyk": [(1, 0, 0, 0), (0, 1, 0, 0), (0, 0, 1, 0), (1, 1, 0, 0), (0, 0, 0, 0)],
    "gray": [(0,), (0.4,), (1,)],
}
# The ways to lay one colour over another but for the two that are met most, and for ColorDodge and ColorBurn: these jump
# where a colour is full or none, and a hair off that every program is on another side.
FOR_INKS = ["Screen", "Overlay", "Darken", "Lighten", "HardLight", "SoftLight"]
FOR_TONES = ["Hue", "Saturation", "Color", "Luminosity"]
FOR_LIGHTS = ["Difference", "Exclusion", *FOR_TONES]
# How light what is in a mask is; and what nothing else in it is as light as.
LIGHTS = [("gray", (one,)) for one in (0, 0, 0.25, 0.5, 1, 1, 1, 1)] + [("rgb", (1, 0, 0)), ("rgb", (0, 1, 1))]
OWN_LIGHTS = [0.87, 0.37, 0.63, 0.12, 0.75]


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
        self.in_mask = False
        self.parts = [self.thing(0) for _ in range(rnd.randint(2, 12))]

    @property
    def sheet(self):
        return self.w + self.off[0] + self.more[0], self.h + self.off[1] + self.more[1]

    def colour(self, white=0.18):
        rnd = self.rnd
        if self.in_mask:
            return rnd.choice(LIGHTS)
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
            return self.polygon(self.corners()), rnd.random() < 0.3
        if kind < 0.62:
            bent = [(x + rnd.uniform(-8, 8), y + rnd.uniform(-8, 8)) for x, y in self.corners()]
            return self.polygon(bent), rnd.random() < 0.3
        at, long, _ = self.side()
        wide, high = rnd.uniform(1, 40), rnd.uniform(1, 40)
        x, y = at(rnd.uniform(0, long), self.depth() - rnd.choice([wide, high, rnd.uniform(0, 40)]))
        bow = ellipse(x, y, wide, high, rnd.random() < 0.5)
        if kind < 0.85:
            return bow, rnd.random() < 0.3
        part = rnd.uniform(0.2, 0.95)
        return bow + ellipse(x, y, wide * part, high * part, rnd.random() < 0.5), rnd.random() < 0.5

    def polygon(self, points):
        """Straight sides, some of them written as bends whose handles lie on the way: ("s", …)."""
        rnd = self.rnd
        drawn = [("m", [points[0]])]
        for one, other in zip(points, [*points[1:], points[0]], strict=True):
            if rnd.random() < 0.15:
                on = [rnd.choice([0, 1 / 3, 2 / 3, 1, rnd.random()]) for _ in range(2)]
                drawn.append(("s", [*[(one[0] + (other[0] - one[0]) * t, one[1] + (other[1] - one[1]) * t) for t in on], other]))
            elif other is not points[0]:
                drawn.append(("l", [other]))
        return [*drawn, ("h", [])]

    def frame(self):
        return (self.polygon(self.corners()), False) if self.rnd.random() < 0.3 else self.outline()

    def thing(self, depth):
        rnd = self.rnd
        made = {
            "frames": [self.frame() for _ in range(rnd.choice([0, 0, 0, 0, 1, 1, 2]))],
            "alpha": rnd.choice([1, 1, 1, 1, 1, 1, 0.5, 0.7]),
            "blend": rnd.choice(["Normal"] * 18 + ["Multiply"] * 2 + [rnd.choice([*FOR_INKS, *FOR_LIGHTS])] * 2),
            "mask": self.mask(depth) if rnd.random() < (0.05 if self.in_mask else 0.12) and depth < 5 else None,
        }
        kinds = {"fill": 52, "line": 18, "picture": 18, "shade": 7, "form": 5}
        if self.in_mask:
            kinds = {"fill": 45, "line": 5, "picture": 15, "shade": 35}
        elif depth > 1:
            kinds = {"fill": 52, "line": 18, "picture": 30}
        kind = rnd.choices(list(kinds), kinds.values())[0]
        if kind == "fill":
            made.update(kind="fill", outline=self.outline(), colour=self.colour())
        elif kind == "line":
            width, cap, join = rnd.choice([0.1, 0.2, 0.5, 1, 2, 5, 8]), rnd.randrange(3), rnd.randrange(3)
            made.update(kind="line", width=width, cap=cap, join=join, colour=self.colour())
            closed = rnd.random() < 0.5
            made["outline"] = [one for one in self.outline()[0] if closed or one[0] != "h"], False
            if rnd.random() < 0.35:
                made["fill"], made["fill alpha"] = self.colour(), rnd.choice([1, 1, 0.5, made["alpha"]])
        elif kind == "picture":
            made.update(kind="picture", **self.picture())
        elif kind == "shade":
            made.update(kind="shade", outline=self.outline(), **self.shade())
            if made["alpha"] != 1:
                made["under"] = None  # which PDFium lays there whole, and MuPDF on black
        else:
            made.update(kind="form", parts=[self.thing(depth + 1) for _ in range(rnd.randint(1, 4))])
            made["group"], made["isolated"] = rnd.random() < 0.6, rnd.random() < 0.6
            # Of one whose parts knock each other out PDFium knows nothing, and MuPDF draws half of a white in it as grey, and lets
            # what a mask hides knock out nothing: by the standard it does.
            clear = [one for one in made["parts"] if one["alpha"] != 1]
            made["knocks"] = rnd.random() < 0.2 and all(one["kind"] == "fill" and one["colour"] not in WHITE for one in clear)
            made["knocks"] &= not any(one["mask"] or one.get("seen") for one in made["parts"])
            if not made["group"]:
                made.update(alpha=1, blend="Normal", mask=None)
        if made["blend"] in FOR_LIGHTS and has_ink(made):
            made["blend"] = "Multiply"  # what comes of an ink of its own in these ways is another thing on paper than on a screen
        return made

    def mask(self, depth):
        """
        What says how much of a thing is seen where: a drawing, by how light it is or how much it covers; what it lies on, what
        is made of that, and what it is cut to.
        """
        rnd, before = self.rnd, self.in_mask
        self.in_mask = True
        made = {
            "light": rnd.random() < 0.7,
            "parts": [self.thing(depth + 2) for _ in range(rnd.choice([1, 1, 2, 3]))],
            "space": rnd.choice(["Gray", "Gray", "RGB"]),
            "ground": rnd.choice([None, None, None, 0, 0.5, 1]),
            "turned": rnd.choice(["no", "no", "no", "no", "power", "program"]),
            "box": [-60, -60, 260, 260],
        }
        if rnd.random() < 0.15:
            (x0, y0), _, (x1, y1), _ = self.corners()
            made["box"] = [min(x0, x1), min(y0, y1), max(x0, x1), max(y0, y1)]
        self.in_mask = before
        return made

    def shade(self):
        """A gradient: where it goes from and to, and whether on; its colours; a frame of its own; what is under it."""
        rnd = self.rnd
        space = rnd.choice(["gray", "gray", "rgb"] if self.in_mask else ["rgb", "rgb", "cmyk", "gray"])
        made = {
            "way": rnd.choice(["along", "along", "along", "round", "round", "by place", "mesh"]),
            "space": space,
            "goes on": (rnd.random() < 0.5, rnd.random() < 0.5),
            "as pattern": rnd.random() < 0.5,
            "box": None,
            "under": rnd.choice(SHADES[space]) if rnd.random() < 0.2 else None,
        }
        if made["way"] == "by place":
            made["under"] = None  # which MuPDF leaves out there
        # What is under one that has a box of its own lies in that too by some programs, by others not.
        if not made["under"] and rnd.random() < 0.15:
            (x0, y0), _, (x1, y1), _ = self.corners()
            made["box"] = [min(x0, x1), min(y0, y1), max(x0, x1), max(y0, y1)]
        # From one colour to another and on to more, each evenly or not; between two there may be a step.
        ends = sorted(rnd.random() for _ in range(rnd.choice([0, 0, 0, 1, 2])))
        colours = [rnd.choice(SHADES[space]) for _ in range(len(ends) + 2)]
        starts = [rnd.choice(SHADES[space]) if rnd.random() < 0.2 else one for one in colours[:-1]]
        made["function"] = (
            rnd.choice(["parts", "parts", "table", "program"]),
            ends,
            list(zip(starts, colours[1:], strict=True)),
            rnd.choice([1, 1, 2]),
        )
        at, long, deep = self.side()
        if made["way"] == "along":
            if rnd.random() < 0.7:  # it ends along a side, or a little aslant
                along, slant = rnd.uniform(0, long), rnd.choice([0, 0, 0, rnd.uniform(-3, 3)])
                axis = [*at(along, self.depth()), *at(along + slant, -rnd.uniform(3, deep))]
                axis = axis if rnd.random() < 0.5 else axis[2:] + axis[:2]
            else:
                axis = [rnd.uniform(0, 60) for _ in range(4)]
            made["axis"] = axis
        elif made["way"] == "round":
            size, less = rnd.uniform(4, 60), rnd.choice([0, 0, rnd.uniform(0.1, 0.8)])
            x, y = at(rnd.uniform(0, long), self.depth() - rnd.choice([size, rnd.uniform(0, 40)]))
            off = rnd.choice([0, 0, rnd.uniform(0, 1), 1.6]) * size * (1 - less)
            angle = rnd.uniform(0, 2 * math.pi)
            one, other = [x, y, size], [x + off * math.cos(angle), y + off * math.sin(angle), size * less]
            made["circles"] = [*one, *other] if rnd.random() < 0.5 else [*other, *one]
        else:
            made["corners"] = self.corners()
            made["mesh"], made["bow"] = rnd.choice([4, 5, 6, 7]), rnd.choice([0, 0, rnd.uniform(-5, 5)])
            # The colour of each corner, all the way round; or how far along the gradient it is.
            made["mix"] = [rnd.choice(SHADES[space]) for _ in range(4)] if rnd.random() < 0.5 else None
        return made

    def picture(self):
        rnd = self.rnd
        across, down = rnd.randint(1, 10), rnd.randint(1, 10)
        space = rnd.choice(["gray", "gray", "rgb", "stencil"] if self.in_mask else ["rgb", "rgb", "cmyk", "gray", "stencil"])
        corners = self.corners()
        if rnd.random() < 0.5:
            corners = corners[1:] + corners[:1]
        (x0, y0), (x1, y1), _, (x3, y3) = corners
        # No finer than what it is judged by.
        across = min(across, max(1, int(math.hypot(x1 - x0, y1 - y0) / 0.3)))
        down = min(down, max(1, int(math.hypot(x3 - x0, y3 - y0) / 0.3)))
        colours = {
            "rgb": [*RGB, (1, 1, 1)],
            "cmyk": [*CMYK, (0, 0, 0, 0)],
            "gray": [(0,), (0.4,), (1,)],
            "stencil": [(0,), (1,)],
        }[space]
        blocks = [[rnd.choice(colours) for _ in range(across)] for _ in range(down)]
        seen = None
        if space != "stencil" and rnd.random() < 0.3:
            seen = [[rnd.choice([0, 1, 1, 0.5]) for _ in range(rnd.randint(1, 5))]]
        at = x1 - x0, y1 - y0, x3 - x0, y3 - y0, x0, y0
        fine = rnd.random() < 0.5
        return {"space": space, "blocks": blocks, "seen": seen, "at": at, "colour": self.colour(0.05), "fine": fine}


def dots(part):
    """
    How many dots each block of a picture has in the file that is looked at, both ways, and how many mm 8 of these are. Whole
    eights: what ends in the middle of one is held to the pages that are one picture.
    """
    a, b, c, d, _, _ = part["at"]
    found = []
    for long, cells in ((math.hypot(a, b), len(part["blocks"][0])), (math.hypot(c, d), len(part["blocks"]))):
        many = max(2, min(190 // cells, round(long / cells * 2))) if part["fine"] else 2
        found.append((8 * many, long / cells / many))
    return found


def every(parts):
    """All things there are, with those in groups and in masks."""
    for part in parts:
        yield part
        yield from every(part.get("parts", []))
        yield from every(part["mask"]["parts"] if part.get("mask") else [])


def has_ink(part):
    """Whether anything in it is drawn with an ink that has a name of its own."""
    return any(one.get(key, "none")[0] == "spot" for one in every([part]) for key in ("colour", "fill"))


def is_guide(part):
    """A thin line in an ink of its own: for a plotter, unless something else is printed in that ink."""
    return part["kind"] == "line" and part["colour"][0] == "spot" and part["width"] <= 1


def printed(parts):
    """Which of the inks with names something is drawn in that isn't such a line, and in no mask."""
    found = set()
    for part in parts:
        found |= printed(part.get("parts", []))
        for key in ("fill",) if is_guide(part) else ("fill", "colour"):
            kind, how = part.get(key, ("none", None))
            if kind == "spot":
                found.add(how[0])
    return found


def light(inks):
    """A colour made of the four inks as lights, in the plain way of the standard's: every program has another one."""
    return tuple(1 - min(1, one + inks[3]) for one in inks[:3])


def polygon(points):
    return [("m", [points[0]])] + [("l", [one]) for one in points[1:]] + [("h", [])]


def sides(part):
    """The sides of a patch of a mesh, all the way round: a corner, two handles, the next corner."""
    points, bow = part["corners"], part["bow"]
    round_ = []
    for (x0, y0), (x1, y1) in zip(points, [*points[1:], points[0]], strict=True):
        far = math.hypot(x1 - x0, y1 - y0)
        out = (y1 - y0) / far * bow, (x0 - x1) / far * bow
        round_.append([(x0, y0), *[(x0 + (x1 - x0) * t + out[0], y0 + (y1 - y0) * t + out[1]) for t in (1 / 3, 2 / 3)], (x1, y1)])
    return round_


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
    words = [("c" if word == "s" else word, [v for point in points for v in point]) for word, points in outline]
    return " ".join((said(*numbers) + " " + word).strip() for word, numbers in words)


class Pdf:
    """
    A file with that page. `judged`: as what is really there is judged by, with finer pictures and without what is for a
    plotter; `apart`: each picture, shade and named ink in a colour of its own, to see what goes on; 2: in the opposite one, for
    the lighter of two, or the darker, is only one of them; 3: in yet another, for of two only the hue may count, and be the same.
    """

    def __init__(self, scene, apart=False, judged=False):
        self.scene, self.apart, self.judged = scene, apart, judged
        self.objects = [b"", b""]
        self.colours = self.inside = self.lights = 0
        self.in_mask = False
        self.printed = printed(scene.parts)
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
        """A colour nothing else has, or in a mask a light."""
        if self.in_mask:
            self.lights += 1
            colour = (OWN_LIGHTS[self.lights % len(OWN_LIGHTS)],) * 3
        else:
            self.colours += 1
            k = self.colours
            if self.apart == 3:
                return tuple(0.04 + 0.92 * (k * one % 1) for one in (0.618034, 0.414214, 0.732051))
            colour = 0.03 + 0.09 * (k * 7 % 11), 0.97 - 0.08 * (k * 5 % 12), 0.05 + 0.13 * (k % 7)
        return tuple(1 - one for one in colour) if self.apart == 2 else colour

    def keep(self, used, kind, value):
        """Names something that is drawn with."""
        name = f"{kind[0]}{len(used.setdefault(kind, {}))}"
        used[kind][name] = value
        return name

    def paint(self, colour, used, line=False):
        kind, parts = colour
        if kind == "cmyk" and self.judged:
            kind, parts = "rgb", light(parts)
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
        if self.judged and is_guide(part) and part["colour"][1][0] not in self.printed:
            if "fill" not in part:
                return
            outline = part["outline"][0], False
            part = {**part, "kind": "fill", "colour": part["fill"], "outline": outline, "alpha": part["fill alpha"]}
        words.append("q")
        words += [path(outline) + (" W* n" if odd else " W n") for outline, odd in part["frames"]]
        fill = part.get("fill alpha", part["alpha"])
        if not fill == part["alpha"] == 1 or part["blend"] != "Normal" or part["mask"]:
            mask = f" /SMask {self.mask(part['mask'])}" if part["mask"] else ""
            how = f"<< /ca {fill} /CA {part['alpha']} /BM /{part['blend']}{mask} >>"
            words.append(f"/{self.keep(used, 'ExtGState', how)} gs")
        words.append(getattr(self, part["kind"])(part, used))
        words.append("Q")

    def mask(self, mask):
        before, self.in_mask = self.in_mask, True
        ground = "" if mask["ground"] is None else f"/BC [{said(*[mask['ground']] * (3 if mask['space'] == 'RGB' else 1))}] "
        turned = {
            "no": lambda: "",
            "power": lambda: "/TR << /FunctionType 2 /Domain [0 1] /N 1 /C0 [1] /C1 [0] >> ",
            "program": lambda: f"/TR {self.stream('/FunctionType 4 /Domain [0 1] /Range [0 1]', b'{ 1 exch sub }')} 0 R ",
        }[mask["turned"]]()
        drawn = self.inner(mask["parts"], f"/Group << /S /Transparency /CS /Device{mask['space']} >>", mask["box"])
        self.in_mask = before
        return f"<< /S /{'Luminosity' if mask['light'] else 'Alpha'} {ground}{turned}/G {drawn} 0 R >>"

    def fill(self, part, used):
        outline, odd = part["outline"]
        return self.paint(part["colour"], used) + " " + path(outline) + (" f*" if odd else " f")

    def line(self, part, used):
        fill = self.paint(part["fill"], used) + " " if "fill" in part else ""
        pen = f"{said(part['width'])} w {part['cap']} J {part['join']} j " + self.paint(part["colour"], used, True)
        return fill + pen + " " + path(part["outline"][0]) + (" B" if fill else " S")

    def shade(self, part, used):
        outline, odd = part["outline"]
        if part["space"] == "cmyk" and self.judged:
            kind, ends, colours, power = part["function"]
            part = {
                **part,
                "space": "rgb",
                "function": (kind, ends, [tuple(map(light, one)) for one in colours], power),
                "under": part["under"] and light(part["under"]),
                "mix": part.get("mix") and [light(one) for one in part["mix"]],
            }
        space, function, under = part["space"], self.function(part), part["under"] if part["as pattern"] else None
        if self.apart:  # one colour, as far as it goes
            colour = said(*self.own())
            space, under = "rgb", under and self.own()
            function = f"<< /FunctionType 2 /Domain [0 1] /N 1 /C0 [{colour}] /C1 [{colour}] >>"
        how = f"/ColorSpace /Device{SPACES[space]} "
        if part["box"]:
            how += f"/BBox [{said(*part['box'])}] "
        if under:
            how += f"/Background [{said(*under)}] "
        goes_on = f"/Extend [{' '.join(str(one).lower() for one in part['goes on'])}]"
        if part["way"] == "along":
            shade = f"<< /ShadingType 2 {how} /Coords [{said(*part['axis'])}] {goes_on} /Function {function} >>"
        elif part["way"] == "round":
            shade = f"<< /ShadingType 3 {how} /Coords [{said(*part['circles'])}] {goes_on} /Function {function} >>"
        elif part["way"] == "by place":
            (x0, y0), (x1, y1), _, (x3, y3) = part["corners"]
            one, other = ([float(v) for v in colour.split()],) * 2 if self.apart else part["function"][2][0]
            table = bytes(round(v * 255) for v in [*one, *other, *other, *one])
            size = f"/FunctionType 0 /Domain [0 1 0 1] /Range [{'0 1 ' * len(one)}] /Size [2 2] /BitsPerSample 8"
            matrix = said(x1 - x0, y1 - y0, x3 - x0, y3 - y0, x0, y0)
            shade = f"<< /ShadingType 1 {how} /Matrix [{matrix}] /Function {self.stream(size, table)} 0 R >>"
        else:
            shade = f"{self.mesh(part, how, function, None if self.apart else part['mix'])} 0 R"
        if part["as pattern"]:
            # Its own space is that of the drawing it is used in, as that begins.
            at = "" if self.inside else f"/Matrix [{said(PT, 0, 0, PT, *[one * PT for one in self.scene.off])}] "
            name = self.keep(used, "Pattern", f"<< /PatternType 2 {at}/Shading {shade} >>")
            return f"/Pattern cs /{name} scn {path(outline)}" + (" f*" if odd else " f")
        return path(outline) + (" W* n" if odd else " W n") + f" /{self.keep(used, 'Shading', shade)} sh"

    def function(self, part):
        """The colours of a gradient: a function for each part of it, a table, or a little program."""
        kind, ends, parts, power = part["function"]
        if kind == "program":
            words = ""
            for i in range(len(parts) - 1, -1, -1):
                (one, other), low, high = parts[i], [0, *ends][i], [*ends, 1][i]
                mixed = [f"{said(b - a)} mul {said(a)} add" for a, b in zip(one, other, strict=True)]
                here = f"{low:.6f} sub {high - low:.6f} div {power} exp " + " exch ".join(
                    [f"dup {one}" for one in mixed[:-1]] + mixed[-1:]
                )
                words = f"dup {high:.6f} lt {{ {here} }} {{ {words} }} ifelse" if words else here
            size = f"/FunctionType 4 /Domain [0 1] /Range [{'0 1 ' * len(parts[0][0])}]"
            return f"{self.stream(size, f'{{ {words} }}'.encode())} 0 R"
        if kind == "table":
            rows = [parts[0][0], *[other for _, other in parts]]
            size = f"/FunctionType 0 /Domain [0 1] /Range [{'0 1 ' * len(rows[0])}] /Size [{len(rows)}] /BitsPerSample 8"
            return f"{self.stream(size, bytes(round(v * 255) for row in rows for v in row))} 0 R"
        each = [f"<< /FunctionType 2 /Domain [0 1] /N {power} /C0 [{said(*one)}] /C1 [{said(*other)}] >>" for one, other in parts]
        if len(each) == 1:
            return each[0]
        bounds, encode = said(*ends), "0 1 " * len(each)
        return f"<< /FunctionType 3 /Domain [0 1] /Bounds [{bounds}] /Encode [{encode}] /Functions [{' '.join(each)}] >>"

    def mesh(self, part, how, function, mix):
        """
        Triangles (4), rows of corners (5) or a patch (6, 7), with the colour of each corner, or how far along the gradient it is.
        """
        kind = part["mesh"]
        # Of the corners as they go round.
        colours = (
            [bytes(round(one * 255) for one in colour) for colour in mix] if mix else [bytes([one]) for one in (0, 90, 255, 170)]
        )

        def spot(x, y):
            return struct.pack(">II", *(round((one + 100) / 400 * (2**32 - 1)) for one in (x, y)))

        points = part["corners"]
        if kind < 6:
            flags = [b"\0", b"\0", b"\0", b"\1"] if kind == 4 else [b""] * 4
            data = b"".join(flag + spot(*points[one]) + colours[one] for flag, one in zip(flags, (0, 1, 3, 2), strict=True))
        else:
            round_ = [at for side in sides(part) for at in side[:3]]
            # Those inside, as they are where they aren't said; in no order that matters.
            middle = sum(x for x, _ in points) / 4, sum(y for _, y in points) / 4
            inner = [((x * 4 + middle[0] * 5) / 9, (y * 4 + middle[1] * 5) / 9) for x, y in points] if kind == 7 else []
            data = b"\0" + b"".join(spot(*at) for at in [*round_, *inner]) + b"".join(colours)
        size = f"/BitsPerCoordinate 32 /BitsPerComponent 8 /BitsPerFlag 8 /VerticesPerRow 2 /Decode [-100 300 -100 300{' 0 1' * len(colours[0])}]"
        return self.stream(f"/ShadingType {kind} {how} {size}" + ("" if mix else f" /Function {function}"), data)

    def form(self, part, used):
        how = f"/I {str(part['isolated']).lower()} /K {str(part['knocks']).lower()}"
        group = f"/Group << /S /Transparency {how} /CS /DeviceRGB >>" if part["group"] else ""
        return f"/{self.keep(used, 'XObject', f'{self.inner(part["parts"], group, [-60, -60, 260, 260])} 0 R')} Do"

    def inner(self, parts, group, box):
        """A drawing in the drawing."""
        words, used = [], {}
        self.inside += 1
        for one in parts:
            self.draw(one, words, used)
        self.inside -= 1
        head = f"/Type /XObject /Subtype /Form /BBox [{said(*box)}] {group} /Resources {self.resources(used)}"
        return self.stream(head, "\n".join(words).encode())

    def picture(self, part, used):
        space, blocks = part["space"], part["blocks"]
        a, b, c, d, _, _ = part["at"]

        def judged(long, cells):
            # Nearly as many as it is drawn with: MuPDF is up to half a dot off where a picture is turned.
            return max(1, min(1500 // cells, round(long / cells * 15)))

        across, down = judged(math.hypot(a, b), len(blocks[0])), judged(math.hypot(c, d), len(blocks))
        if not self.judged:
            (across, _), (down, _) = dots(part)
        cells, before = np.array(blocks, float), ""
        if space == "stencil":
            before = said(*self.own()) + " rg " if self.apart else self.paint(part["colour"], used) + " "
        elif self.apart:
            cells, space = np.array([[self.own()] * len(blocks[0])] * len(blocks), float), "rgb"
        if space == "cmyk" and self.judged:
            cells, space = 1 - np.minimum(1, cells[..., :3] + cells[..., 3:]), "rgb"
        cells = np.repeat(np.repeat(cells, down, 0), across, 1)
        if space == "stencil":
            data, how = np.packbits((cells[..., 0] > 0.5).astype(np.uint8), axis=1), "/ImageMask true /BitsPerComponent 1"
        else:
            data, how = (cells * 255).round().astype(np.uint8), f"/ColorSpace /Device{SPACES[space]} /BitsPerComponent 8"
        if part["seen"]:
            seen = np.array(part["seen"], float)
            if self.apart:
                seen = np.ceil(seen)  # how much of it is seen is the picture's own matter too
            seen = np.repeat(np.repeat(seen, 16, 0), judged(math.hypot(a, b), seen.shape[1]) if self.judged else 16, 1)
            how += f" /SMask {self.image(seen, '/ColorSpace /DeviceGray /BitsPerComponent 8', (seen * 255).round().astype(np.uint8))} 0 R"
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
