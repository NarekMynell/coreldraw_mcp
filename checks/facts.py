# /// script
# requires-python = ">=3.12"
# dependencies = ["numpy", "pymupdf"]
# ///
"""
What check_pdf tells of a page besides its cut line, held to MuPDF on random pages of three kinds.

things: in every kind of colour, drawn straight, in forms, patterns and gradients, hidden, cut off or white. The colours and
        inks that are told, the thinnest line and the coarsest picture are held to what MuPDF is told to draw (seen.py); the
        fonts that aren't in the file, and bars as thin as a line, to how the page was made.
white:  something white on a ground, set to overprint or not: what is told to print nothing, to whether it is seen in
        MuPDF's picture of the page in the four inks.
ink:    much ink over ink: how much is told to come together in one place, and where, to the same picture.

Run by uv: `uv run --no-project checks/facts.py`; one part or one page: `facts.py KIND SEED COUNT [NUMBER]`.
"""

import collections
import json
import math
import random
import re
import sys
import time
import zlib

import numpy as np
import pymupdf
import seen
from common import WORK, Server, pdf, receipt, side_by_side
from pymupdf import mupdf

MM = 72 / 25.4
HAIR = 0.088  # mm: a quarter point, what is thinner is told of
SEEDS, EACH = 4, {"things": 250, "white": 250, "ink": 150}
FOUR = ["Cyan", "Magenta", "Yellow", "Black"]


def number(value):
    return f"{value:.5f}".rstrip("0").rstrip(".") if value else "0"


def words(*values):
    return " ".join(number(value) if isinstance(value, (int, float)) else value for value in values)


class Paper:
    """A page, what it is drawn with, and what else a file needs."""

    def __init__(self, rnd, wide, high, round_it=0):
        self.rnd, self.wide, self.high = rnd, wide, high
        self._objects = [b"", b"", b"", b""]  # the catalog, the pages, the page, what things are drawn with
        self._named = collections.defaultdict(dict)
        self._layers, self._round = [], round_it

    def add(self, dictionary, data=None):
        """An object more; how it is spoken of."""
        if data is not None:
            data = data if isinstance(data, bytes) else data.encode("latin-1")
            packed = zlib.compress(data)
            whole = f"<< {dictionary} /Filter /FlateDecode /Length {len(packed)} >>\nstream\n".encode() + packed + b"\nendstream"
        else:
            whole = dictionary.encode("latin-1")
        self._objects.append(whole)
        return f"{len(self._objects)} 0 R"

    def named(self, kind, what):
        """Something to draw with, by the name it is given."""
        names = self._named[kind]
        if what not in names:
            names[what] = f"/{kind[0]}{len(names) + 1}"
        return names[what]

    def hidden_layer(self):
        layer = self.add("<< /Type /OCG /Name (hidden) >>")
        self._layers.append(layer)
        return self.named("Properties", layer)

    def form(self, drawing, more=""):
        return self.named("XObject", self.add(f"/Type /XObject /Subtype /Form /Resources 4 0 R {more}", drawing))

    def bytes(self, drawing):
        page = self.add("", f"{number(MM)} 0 0 {number(MM)} 0 0 cm {drawing}")
        layers = " ".join(self._layers)
        self._objects[0] = (
            f"<< /Type /Catalog /Pages 2 0 R /OCProperties << /OCGs [{layers}] /D << /OFF [{layers}] >> >> >>".encode()
        )
        self._objects[1] = b"<< /Type /Pages /Kids [3 0 R] /Count 1 >>"
        cut = words(0, 0, self.wide * MM, self.high * MM)
        far = self._round * MM
        paper = words(-far, -far, self.wide * MM + far, self.high * MM + far)
        self._objects[2] = (
            f"<< /Type /Page /Parent 2 0 R /MediaBox [{paper}] /TrimBox [{cut}] /Resources 4 0 R /Contents {page} >>".encode()
        )
        kinds = (
            f"/{kind} << {' '.join(f'{name} {what}' for what, name in names.items())} >>" for kind, names in self._named.items()
        )
        self._objects[3] = f"<< {' '.join(kinds)} >>".encode("latin-1")
        return pdf(self._objects)

    # ------------------------------------------------------------ colours

    def space(self, but=()):
        """A space of colours: how it is named, how many parts it has, what is white in it, and which parts are surely not."""
        rnd = self.rnd
        point = "/WhitePoint [0.9505 1 1.089]"
        kind = rnd.choice([one for one in SPACES if one not in but])
        if kind in ("gray", "rgb", "cmyk"):
            parts = {"gray": 1, "rgb": 3, "cmyk": 4}[kind]
            return f"/Device{ {'gray': 'Gray'}.get(kind, kind.upper()) }", parts, [0 if kind == "cmyk" else 1] * parts
        if kind == "own gray":
            return f"[/CalGray << {point} >>]", 1, [1]
        if kind == "own rgb":
            return f"[/CalRGB << {point} >>]", 3, [1] * 3
        if kind == "lab":
            return f"[/Lab << {point} /Range [-100 100 -100 100] >>]", 3, [100, 0, 0]
        if kind == "profile":
            parts = rnd.choice([1, 3, 4])
            return (
                f"[/ICCBased {self.add(f'/N {parts}', 'no profile: MuPDF goes by how many parts it has')}]",
                parts,
                [int(parts < 4)] * parts,
            )
        if kind == "indexed":
            base, parts, white = rnd.choice(
                [("/DeviceRGB", 3, "FF"), ("/DeviceCMYK", 4, "00"), ("/DeviceGray", 1, "FF"), (self.ink(["Gold"]), 1, "00")]
            )
            return f"[/Indexed {base} 1 <{white * parts}{'80' * parts}>]", 0, [0]
        names = rnd.choice(
            [["CutContour"], ["PANTONE 485 C"], ["Black"], ["Cyan"], ["Gold", "Black"], ["Cyan", "Magenta"], ["White", "Gold"]]
        )
        return self.ink(names), len(names), [0] * len(names)

    def ink(self, names):
        """Inks by their names, and how they look in the four."""
        said = [f"/{one.replace(' ', '#20')}" for one in names]
        if len(names) == 1:
            look = words(*(float(one == names[0]) for one in FOUR)) if names[0] in FOUR else "0 0 0 0.6"
            way = self.add(f"<< /FunctionType 2 /Domain [0 1] /C0 [0 0 0 0] /C1 [{look}] /N 1 >>")
            return f"[/Separation {said[0]} /DeviceCMYK {way}]"
        look = "{ 0 0 }" if names == ["Cyan", "Magenta"] else "{ exch pop 0 exch 0 exch 0 exch }"  # else the second one as black
        way = self.add("/FunctionType 4 /Domain [0 1 0 1] /Range [0 1 0 1 0 1 0 1]", look)
        return f"[/DeviceN [{' '.join(said)}] /DeviceCMYK {way}]"

    def colour(self, fill=True, white=False, but=()):
        """Words that set a colour, which is white or plainly isn't."""
        rnd = self.rnd
        space, parts, bare = self.space(but)
        if parts == 0:
            mix = [0 if white else 1]
        elif white:
            mix = bare
        elif space.startswith("[/Lab"):
            mix = [rnd.uniform(0, 80), rnd.uniform(-60, 60), rnd.uniform(-60, 60)]
        else:
            mix = [rnd.choice([0, 1, rnd.random()]) for _ in range(parts)]
            mix[rnd.randrange(parts)] = rnd.uniform(0, 0.8) if bare[0] == 1 else rnd.uniform(0.2, 1)
        brief = {"/DeviceGray": "g", "/DeviceRGB": "rg", "/DeviceCMYK": "k"}.get(space)
        if brief and rnd.random() < 0.7:
            return words(*mix, brief if fill else brief.upper())
        name = space if brief else self.named("ColorSpace", space)
        return words(name, "cs" if fill else "CS", *mix, rnd.choice(["sc", "scn"]) if fill else rnd.choice(["SC", "SCN"]))

    def gradient(self, but=()):
        """A gradient of a kind of colour, from one side of a square of 10 to the other."""
        space, parts, bare = self.space(but=("indexed", *but))
        ends = [
            [round(self.rnd.uniform(0, 0.6), 2) if bare[0] else round(self.rnd.uniform(0.2, 1), 2) for _ in range(parts)]
            for _ in range(2)
        ]
        way = f"<< /FunctionType 2 /Domain [0 1] /C0 [{words(*ends[0])}] /C1 [{words(*ends[1])}] /N 1 >>"
        ring = self.rnd.random() < 0.4
        where = "[5 5 0 5 5 9]" if ring else "[0 0 10 0]"
        return f"<< /ShadingType {3 if ring else 2} /ColorSpace {space} /Coords {where} /Extend [true true] /Function {way} >>"


SPACES = ["gray", "rgb", "cmyk", "own gray", "own rgb", "lab", "profile", "indexed", "inks", "inks"]


# ------------------------------------------------------------ things in every kind of colour


class Things(Paper):
    """A page of cells of 20 mm, a thing in each, on it and beside it."""

    def __init__(self, rnd):
        super().__init__(rnd, 100, 60, round_it=30)
        self.thin, self.lacks = [], set()  # bars thinner than a hairline, mm; fonts that aren't in the file and are read
        # There is a pattern in it, whose things MuPDF draws as often as they come; how fine the pictures are that it doesn't tell of.
        self.repeats, self.fine = False, []
        cells = [self._cell(column * 20 + 3, row * 20 + 3) for column in range(5) for row in range(3) if rnd.random() < 0.6]
        beside = [self._cell(x, y, "beside") for x, y in ((-27, 13), (113, 30), (40, -27)) if rnd.random() < 0.5]
        whole = cells + beside
        rnd.shuffle(whole)
        self.drawing = "\n".join(whole) or "0 g 10 10 9 9 re f"

    def _cell(self, x, y, unseen=""):
        """Something about 14 mm large with its lower left corner here."""
        rnd = self.rnd
        if not unseen and rnd.random() < 0.2:
            unseen = rnd.choice(["layer", "clip", "bare"])
        drawn = self._thing(unseen, 0)
        if unseen == "layer":
            drawn = f"/OC {self.hidden_layer()} BDC {drawn} EMC"
        elif unseen == "clip":
            drawn = f"{40 if x < 50 else -40} 0 9 9 re W n {drawn}"
        elif unseen == "bare":
            drawn = f"{self.named('ExtGState', '<< /ca 0 /CA 0 >>')} gs {drawn}"
        return f"q 1 0 0 1 {words(x, y)} cm {drawn} Q"

    def _thing(self, unseen, depth):
        """Something in a square of 14 by 14, laid as it falls."""
        rnd = self.rnd
        kinds = [
            "shape",
            "line",
            "picture",
            "text",
            "gradient",
            "white",
            *(["form", "bar", "tiles"] if depth == 0 else ["form"] * (depth == 1)),
        ]
        if unseen == "bare" and depth == 0:  # MuPDF draws what a pattern is made of all the same
            kinds.remove("tiles")
        kind = rnd.choice(kinds)
        if kind == "bar" and unseen:
            kind = "shape"
        turn, size = rnd.choice([0, 0, 90, rnd.uniform(0, 360)]), rnd.choice([1, 1, rnd.uniform(0.4, 1)])
        a, b = size * math.cos(math.radians(turn)), size * math.sin(math.radians(turn))
        lean, flip = rnd.choice([0, 0, rnd.uniform(-0.4, 0.4)]), rnd.choice([1, 1, -1])
        at = (a, b, (lean * a - b) * flip, (lean * b + a) * flip, 7, 7)
        return f"q {words(*at)} cm {getattr(self, '_' + kind)(unseen, depth, at)} Q"

    def _path(self):
        """A closed way round the middle, at least 6 across."""
        rnd = self.rnd
        far = rnd.uniform(3.2, 4.6)
        if rnd.random() < 0.4:
            return f"{words(-far, -far * 0.8, 2 * far, 1.6 * far)} re"
        corners = [(far * math.cos(i * math.tau / 6), far * math.sin(i * math.tau / 6)) for i in range(6)]
        if rnd.random() < 0.5:
            return f"{words(*corners[0])} m " + " ".join(f"{words(*one)} l" for one in corners[1:]) + " h"
        k = 0.5523 * far
        return f"{words(far, 0)} m {words(far, k, k, far, 0, far)} c {words(-k, far, -far, k, -far, 0)} c {words(-far, -k, -k, -far, 0, -far)} c {words(k, -far, far, -k, far, 0)} c h"

    def _shape(self, unseen, depth, at):
        rnd = self.rnd
        how = rnd.choice(["f", "f*", "F", "B", "B*", "b"])
        pen = f"{self.colour(fill=False)} {words(self._pen())} w " if how in "B B* b" else ""
        return f"{self.colour()} {pen}{self._path()} {how}"

    def _pen(self):
        return self.rnd.choice([0.02, 0.05, 0.1, 0.25, self.rnd.uniform(0.3, 1.5)])

    def _line(self, unseen, depth, at):
        rnd = self.rnd
        dash = rnd.choice(["", "", "[2 1] 0 d ", "[0.5] 0.2 d "])
        way = rnd.choice(["-5 -4 m 5 4 l", "-5 0 m -2 5 2 -5 5 0 c", self._path(), "-4 -4 m 4 -4 l 4 4 l"])
        how = rnd.choice(["S", "s"])
        if rnd.random() < 0.2:  # through a gradient
            return f"/Pattern CS {self._shade()} SCN {words(self._pen())} w {dash}{way} {how}"
        return f"{self.colour(fill=False)} {words(self._pen())} w {rnd.randrange(3)} J {dash}{way} {how}"

    def _shade(self):
        # A pattern lies on the page, whatever is drawn in it: large enough to be wherever it is used.
        return self.named("Pattern", f"<< /PatternType 2 /Shading {self.gradient()} /Matrix [{words(20, 0, 0, 20, 0, 0)}] >>")

    def _picture(self, unseen, depth, at):
        rnd = self.rnd
        wide, high = rnd.randint(3, 260), rnd.randint(3, 260)
        across, up = rnd.uniform(3, 9), rnd.uniform(3, 9)
        lay = f"{words(across, 0, 0, up, -across / 2, -up / 2)} cm"
        if rnd.random() < 0.35:
            stencil = self.named(
                "XObject",
                self.add(
                    f"/Type /XObject /Subtype /Image /Width {wide} /Height {high} /ImageMask true", bytes((wide + 7) // 8 * high)
                ),
            )
            way = rnd.choice(["plain", "gradient", "tiles"] if depth == 0 and unseen != "bare" else ["plain", "gradient"])
            if way == "tiles" and not unseen:
                self.fine.append(min(wide / across / math.hypot(at[0], at[1]), high / up / math.hypot(at[2], at[3])) * 25.4)
            pattern = self._shade() if way == "gradient" else self._tile(at, unseen) if way == "tiles" else None
            colour = f"/Pattern cs {pattern} scn" if pattern else self.colour()
            return f"{colour} {lay} {stencil} Do"
        space, parts, _ = self.space()
        bits = rnd.choice([1, 8, 8])
        dots = bytes((wide * max(1, parts) * bits + 7) // 8 * high)
        if wide * high < 4000 and rnd.random() < 0.4:
            named = space if space.startswith("/") else self.named("ColorSpace", space)
            return f"{lay} BI /W {wide} /H {high} /BPC {bits} /CS {named} /F /AHx ID {dots.hex()}> EI"
        said = f"/Type /XObject /Subtype /Image /Width {wide} /Height {high} /BitsPerComponent {bits} /ColorSpace {space}"
        return f"{lay} {self.named('XObject', self.add(said, dots))} Do"

    def _text(self, unseen, depth, at):
        """Letters of a font that is in the file or isn't, whose codes say by their names, or by what they read as, what they are."""
        rnd = self.rnd
        letters = "".join(rnd.choice("ABC ") for _ in range(rnd.randint(1, 4)))
        name = rnd.choice(["Helvetica", "Arial", "GHEAGrapalat", "Times-Bold", "ZapfDingbats"])
        font, codes = self._font(name, letters, is_in=(is_in := rnd.random() < 0.4))
        shown = rnd.choice([0, 0, 0, 1, 2, 3])
        if not unseen and shown != 3 and letters.strip() and not is_in:
            self.lacks.add(name)
        colours = self.colour() + (f" {self.colour(fill=False)} 0.2 w" if shown in (1, 2) else "")
        return f"BT {colours} {shown} Tr {font} 5 Tf -6 -2 Td <{codes}> Tj ET"

    def _font(self, name, letters, is_in):
        """A font, and the codes of these letters in it."""
        rnd = self.rnd
        first = rnd.choice([1, 32, 65, 200])
        order = rnd.sample("ABC ", 4)
        code = {letter: first + i for i, letter in enumerate(order)}
        if rnd.random() < 0.3 and not is_in:  # of two bytes a letter
            pairs = " ".join(f"<{code[one]:04X}> <{ord(one):04X}>" for one in order)
            reads = self.add(
                "",
                f"/CIDInit /ProcSet findresource begin begincmap 1 begincodespacerange <0000> <FFFF> endcodespacerange 4 beginbfchar {pairs} endbfchar endcmap end",
            )
            about = f"<< /Type /FontDescriptor /FontName /{name} /Flags 4 /FontBBox [0 -200 1000 900] /Ascent 800 /Descent -200 /CapHeight 700 /ItalicAngle 0 /StemV 80 >>"
            kid = f"<< /Type /Font /Subtype /CIDFontType2 /BaseFont /{name} /CIDSystemInfo << /Registry (Adobe) /Ordering (Identity) /Supplement 0 >> /FontDescriptor {about} /DW 600 >>"
            said = f"<< /Type /Font /Subtype /Type0 /BaseFont /{name} /Encoding /Identity-H /DescendantFonts [{kid}] /ToUnicode {reads} >>"
            return self.named("Font", said), "".join(f"{code[one]:04X}" for one in letters)
        named = " ".join("/space" if one == " " else f"/{one}" for one in order)
        said = f"/Type /Font /Subtype /Type1 /Encoding << /Differences [{first} {named}] >> /FirstChar {first} /LastChar {first + 3} /Widths [600 600 600 600]"
        about = "/Type /FontDescriptor /Flags 4 /FontBBox [0 -200 1000 900] /Ascent 800 /Descent -200 /CapHeight 700 /ItalicAngle 0 /StemV 80"
        if is_in:
            file = self.add("/Subtype /Type1C", LETTERS)
            said += f" /BaseFont /ABCDEF+{name} /FontDescriptor << {about} /FontName /ABCDEF+{name} /FontFile3 {file} >>"
        else:
            said += f" /BaseFont /{name}" + (f" /FontDescriptor << {about} /FontName /{name} >>" if rnd.random() < 0.5 else "")
        return self.named("Font", f"<< {said} >>"), "".join(f"{code[one]:02X}" for one in letters)

    def _gradient(self, unseen, depth, at):
        rnd = self.rnd
        if rnd.random() < 0.5:
            return f"/Pattern cs {self._shade()} scn {self._path()} f"
        return f"{self._path()} W n {self.named('Shading', self.gradient())} sh"

    def _tile(self, at, unseen):
        """A pattern, made of a few things of its own, small enough to be whole in what is filled with it."""
        rnd = self.rnd
        self.repeats = True
        # It lies on the page, not in the thing.
        size = rnd.uniform(0.3, 0.8) * math.sqrt(abs(at[0] * at[3] - at[1] * at[2])) / 9 * MM
        parts = [
            f"{self.colour()} 1 1 3 3 re f",
            f"{self.colour(fill=False)} {words(rnd.uniform(0.5, 3))} w 5 0 m 5 9 l S",
        ]
        drawn = " ".join(f"q {one} Q" for one in rnd.sample(parts, rnd.randint(1, 2)))
        if rnd.random() < 0.5:
            wide = rnd.randint(3, 90)
            dots = self.add(
                f"/Type /XObject /Subtype /Image /Width {wide} /Height {wide} /BitsPerComponent 8 /ColorSpace /DeviceCMYK",
                bytes([99]) * (4 * wide * wide),
            )
            drawn += f" 4 0 0 4 5 5 cm {self.named('XObject', dots)} Do"
            if not unseen:
                self.fine.append(wide / (4 * size / 72))
        said = f"/Type /Pattern /PatternType 1 /PaintType 1 /TilingType 1 /BBox [0 0 9 9] /XStep 9 /YStep 9 /Matrix [{words(size, 0, 0, size, 0, 0)}] /Resources 4 0 R"
        return self.named("Pattern", self.add(said, drawn))

    def _tiles(self, unseen, depth, at):
        return f"/Pattern cs {self._tile(at, unseen)} scn {self._path()} f"

    def _white(self, unseen, depth, at):
        """White on the bare paper, which is nothing, or on a ground."""
        rnd = self.rnd
        ground = f"{self.colour()} -6 -6 12 12 re f " if rnd.random() < 0.6 else ""
        if rnd.random() < 0.5:
            return f"{ground}{self.colour(white=True)} -3 -3 6 6 re f"
        return f"{ground}{self.colour(fill=False, white=True)} {words(self._pen())} w -3 -3 m 3 2 l S"

    def _bar(self, unseen, depth, at):
        """A filled bar as thin as a line, or not quite."""
        rnd = self.rnd
        thick, long = rnd.choice([0.03, 0.06, 0.12, rnd.uniform(0.02, 0.2)]), rnd.uniform(3, 9)
        a, b, c, d, *_ = at
        true = abs(a * d - b * c) * thick / math.hypot(a, b)  # what it covers, by how long it has become
        if abs(true - HAIR) < 0.002:
            return self._shape(unseen, depth, at)
        if true < HAIR:
            self.thin.append(true)
        return f"{self.colour(but=('inks', 'indexed'))} {words(-long / 2, 0, long, thick)} re f"

    def _form(self, unseen, depth, at):
        """A drawing in the drawing, in a frame that leaves all of it."""
        rnd = self.rnd
        group = rnd.choice(["", "", "/Group << /S /Transparency >>", "/Group << /S /Transparency /I true >>"])
        size = rnd.uniform(0.5, 1.5)
        inner = f"q 0.45 0 0 0.45 0 0 cm {self._thing(unseen, depth + 1)} Q q 0.45 0 0 0.45 -6.5 -6.5 cm {self._thing(unseen, depth + 1)} Q"
        said = f"/Matrix [{words(size, 0, 0, size, 0, 0)}] /BBox [-9 -9 9 9] {group}"
        return f"{words(1 / size, 0, 0, 1 / size, 0, 0)} cm {self.form(inner, said)} Do"


LETTERS = pymupdf.Font("helv").buffer


def of_things(server, rnd, path):
    """What is wrong with what is told of a random page of things."""
    page = Things(rnd)
    path.write_bytes(page.bytes(page.drawing))
    with pymupdf.open(path) as document:
        drawn = [one for one in seen.things(document[0]) if one.is_there]
    said = server.call("check_pdf", path=str(path))
    if "refused" in said:
        return [said["refused"]]
    wrong = []
    colours = collections.Counter(kind for one in drawn if not one.is_white for kind in one.kinds)
    if (set if page.repeats else dict)(said.get("colors", {})) != (set if page.repeats else dict)(colours):
        wrong.append(f"colours {said.get('colors')} instead of {dict(colours)}")

    # A thin line in an ink of its own is a plotter's, unless that is one of a printer's book, or something else is printed in it.
    inks = {name for one in drawn if not one.is_white and (one.what != "line" or one.width > 1.01) for name in one.kinds}
    printed = {name for name in inks | {"PANTONE 485 C"} if name != "CutContour"}
    lines = [one for one in drawn if one.what == "line"]
    lines = [one for one in lines if one.is_white or one.width > 1.01 or one.kinds <= set(seen.KINDS) or one.kinds & printed]
    grounds = [
        one.seen for one in drawn if one.what != "line" and min(one.seen[2] - one.seen[0], one.seen[3] - one.seen[1]) > 5 * MM
    ]
    on = lambda one: any(
        g[0] < (one.seen[0] + one.seen[2]) / 2 < g[2] and g[1] < (one.seen[1] + one.seen[3]) / 2 < g[3] for g in grounds
    )
    widths = [one.width for one in lines if not one.is_white or on(one)] + page.thin
    width, thinnest = said.get("thinnestLineMm"), min(widths, default=None)
    if (width is None) != (thinnest is None) or width is not None and abs(width - thinnest) > 0.0011:
        wrong.append(f"the thinnest line {width} mm instead of {thinnest}")
    told = any("lines thinner than" in one for one in said.get("notes", []))
    if thinnest is not None and abs(thinnest - HAIR) > 0.001 and told != (thinnest < HAIR):
        wrong.append(f"the thinnest line is {thinnest:.3f} mm, and that is {'told' if told else 'not told'}")

    pictures = [one for one in drawn if one.what in ("picture", "stencil") and not one.is_white]
    if said.get("pictures", 0) != len(pictures) and not page.repeats:
        wrong.append(f"{said.get('pictures', 0)} pictures instead of {len(pictures)}")
    large = (one for one in pictures if min(one.seen[2] - one.seen[0], one.seen[3] - one.seen[1]) > MM)
    fine = [one.dpi for one in large] + page.fine
    dpi, coarsest = said.get("lowestDpi"), min(fine, default=None)
    if (dpi is None) != (coarsest is None) or dpi is not None and abs(dpi - coarsest) > 0.51 + coarsest * 0.0002:
        wrong.append(f"the coarsest picture {dpi} dpi instead of {coarsest}")

    lacks = [one for one in said.get("problems", []) if "aren't in the file" in one]
    names = set(lacks[0].split(": ", 1)[1].split(", ")) if lacks else set()
    if names != page.lacks:
        wrong.append(f"the fonts {sorted(names)} aren't in the file, instead of {sorted(page.lacks)}")
    return wrong


# ------------------------------------------------------------ in the four inks


def pressed(path, dots):
    """What MuPDF makes of a page in the four inks and those with names, with what is set to overprint: so many dots a mm, 0 to 1."""
    document = mupdf.fz_open_document(str(path))
    page = mupdf.fz_load_page(document, 0)
    inks = mupdf.fz_page_separations(page)
    inks = inks if inks.m_internal else mupdf.fz_new_separations(0)
    for i in range(mupdf.fz_count_separations(inks)):
        mupdf.fz_set_separation_behavior(inks, i, mupdf.FZ_SEPARATION_SPOT)
    scale = dots / MM
    picture = mupdf.fz_new_pixmap_from_page_with_separations(page, mupdf.fz_scale(scale, scale), mupdf.fz_device_cmyk(), inks, 0)
    wide, high, parts, step = picture.w(), picture.h(), picture.n(), picture.stride()
    data = np.frombuffer(
        bytes(mupdf.python_memoryview_from_memory(mupdf.ll_fz_pixmap_samples(picture.m_internal), step * high, 0)), np.uint8
    )
    return data.reshape(high, step)[:, : wide * parts].reshape(high, wide, parts) / 255


def of_white(server, rnd, path):
    """What is wrong with what is told of something white on a ground."""
    page = Paper(rnd, 60, 40)
    but = ("own gray", "own rgb", "lab", "profile", "indexed")

    def setting(over, mode, line=False):
        both = "/OP true /op true" if over else "/OP false /op false"
        keys = (
            both
            if line or rnd.random() < 0.5
            else rnd.choice(["/OP false /op true", "/OP true"] if over else ["/OP true /op false", "/op false"])
        )
        return page.named("ExtGState", f"<< {keys} /OPM {mode} >>") + " gs"

    def ground():
        where = rnd.choice(
            ["0 0 60 40 re", "0 0 60 40 re", "5 5 40 30 re", "30 20 m 30 5 l 55 5 l 55 38 l h", "8 7 40 26 re 13 11 30 18 re"]
        )
        way = rnd.choice(["f", "f", "f*"])
        kind = rnd.choice(["plain", "plain", "plain", "picture", "gradient"])
        over = setting(rnd.random() < 0.3, rnd.randrange(2))
        if kind == "plain":
            return f"q {over} {page.colour(but=but)} {where} {way} Q"
        if kind == "gradient":
            return f"q {over} {where} W n {words(6, 0, 0, 4, 0, 0)} cm {page.named('Shading', page.gradient(but))} sh Q"
        space, parts, _ = page.space(but)
        dots = bytes(rnd.randrange(40, 200) for _ in range(parts)) * 100
        said = f"/Type /XObject /Subtype /Image /Width 10 /Height 10 /BitsPerComponent 8 /ColorSpace {space}"
        return f"q {over} 50 0 0 30 5 5 cm {page.named('XObject', page.add(said, dots))} Do Q"

    kind = rnd.choice(["shape", "shape", "line", "text"])
    colour = page.colour(fill=kind != "line", white=True, but=but)
    if " cs " in colour.lower():
        but += ("rgb",)  # it may take only some of the inks out, and nobody can tell which of them an rgb ground is printed with
    drawn = {
        "shape": rnd.choice(["20 10 20 20 re f", "30 20 m 45 20 l 45 30 l 20 30 l h f"]),
        "line": "6 w 15 20 m 45 20 l S",
        "text": f"BT {page.named('Font', '<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold >>')} 14 Tf 15 15 Td (HIM) Tj ET",
    }[kind]
    over, mode = rnd.random() < 0.85, rnd.randrange(2)
    before, within = [ground() for _ in range(rnd.randrange(3))], [ground() for _ in range(rnd.randrange(2))]
    group = rnd.choice(["", "", "/Group << /S /Transparency >>", "/Group << /S /Transparency /I true >>"])

    def whole(over):
        inner = " ".join([*within, f"q {setting(over, mode, True)} {colour} {drawn} Q"])
        return page.bytes(" ".join([*before, page.form(inner, f"/BBox [0 0 60 40] {group}") + " Do" if group else inner]))

    alone = Paper(rnd, 60, 40)
    alone.named("Font", "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold >>")
    pictures = []
    for one in (
        alone.bytes(
            f"0 0 0 1 k 0 0 0 1 K {drawn.replace(page.named('Font', '<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold >>'), '/F1')}"
        ),
        whole(False),
        whole(over),
    ):
        path.write_bytes(one)
        pictures.append(pressed(path, 2))
    lies = pictures[0][:, :, 3] > 0.5
    lost = (np.abs(pictures[2] - pictures[1]).max(2) > 0.02)[lies].mean()
    said = server.call("check_pdf", path=str(path))
    told = any(one.startswith("white set to overprint, which prints nothing") for one in said.get("problems", []))
    if told == (lost > 0) or 0 < lost < 0.15:
        return []
    return [
        f"white {kind}, over {over} {mode}, {colour}: {'told to print nothing' if told else 'not told of'}, and {lost:.0%} of it is lost"
    ]


def of_ink(server, rnd, path):
    """What is wrong with how much ink is told to come together on a page of large things."""
    page = Paper(rnd, 80, 50)
    drawn, alone = [], []
    for _ in range(rnd.randint(2, 8)):
        x, y, wide, high = rnd.uniform(-5, 60), rnd.uniform(-5, 35), rnd.uniform(8, 50), rnd.uniform(8, 35)
        how = [f"/BM /{rnd.choice(['Multiply', 'Darken', 'Normal', 'Normal', 'Normal'])}"]
        if rnd.random() < 0.5:
            how.append(f"/OP true /op true /OPM {rnd.randrange(2)}")
        elif rnd.random() < 0.3 and "Normal" in how[0]:
            how.append(f"/ca {rnd.uniform(0.3, 1):.2f}")
        inks = [rnd.choice([0, 0.5, 0.8, 1, round(rnd.random(), 2)]) for _ in range(4)]
        kind = rnd.choice(["cmyk", "cmyk", "cmyk", "gray", "black", "rgb", "picture", "gradient"])
        alone.append(sum(inks) * 100 * (float(how[1][4:]) if how[1:] and how[1].startswith("/ca") else 1))
        gs = f"{page.named('ExtGState', '<< ' + ' '.join(how) + ' >>')} gs"
        turn = math.radians(rnd.choice([0, 0, rnd.uniform(-40, 40)]))
        lay = f"{words(math.cos(turn), math.sin(turn), -math.sin(turn), math.cos(turn), x, y)} cm"
        box = f"{words(0, 0, wide, high)} re"
        if kind == "picture":
            line = b"".join(bytes(int(255 * one) for one in rnd.choice([inks, inks[::-1]])) * 8 for _ in range(4))
            lines = b"".join(line * 8 for _ in range(4))
            what = page.named(
                "XObject",
                page.add(
                    "/Type /XObject /Subtype /Image /Width 32 /Height 32 /BitsPerComponent 8 /ColorSpace /DeviceCMYK", lines
                ),
            )
            drawn.append(f"q {gs} {lay} {words(wide, 0, 0, high, 0, 0)} cm {what} Do Q")
        elif kind == "gradient":
            way = f"<< /FunctionType 2 /Domain [0 1] /C0 [{words(*inks)}] /C1 [{words(*inks[::-1])}] /N 1 >>"
            shade = page.named(
                "Shading", f"<< /ShadingType 2 /ColorSpace /DeviceCMYK /Coords [0 0 {number(wide)} 0] /Function {way} >>"
            )
            drawn.append(f"q {gs} {lay} {box} W n {shade} sh Q")
        else:
            colour = {
                "cmyk": words(*inks, "k"),
                "gray": words(rnd.choice([0, 0.5]), "g"),
                "rgb": "1 1 1 rg",  # how much ink there will be of another nobody knows
                "black": f"{page.named('ColorSpace', page.ink([rnd.choice(FOUR)]))} cs {words(rnd.choice([0.5, 1]))} scn"
                if kind == "black"
                else "",
            }[kind]
            drawn.append(f"q {gs} {lay} {colour} {box} f Q")
    path.write_bytes(page.bytes("\n".join(drawn)))
    return held_to_ink(server.call("check_pdf", path=str(path)), pressed(path, 2)[:, :, :4].sum(2) * 100, alone)


def held_to_ink(said, sums, alone):
    """What is told of the most ink, held to how much there is at each dot, two of them a mm, and in each thing alone."""

    def of(field, far, least):
        """Of each dot's neighbours, so many dots to each side, the least or the most."""
        whole = np.pad(field, far, constant_values=0)
        parts = [np.roll(whole, (i, j), (0, 1)) for i in range(-far, far + 1) for j in range(-far, far + 1)]
        return (np.minimum if least else np.maximum).reduce(parts)[far:-far, far:-far]

    # So much there is over 4 by 4 mm, where nobody can miss it; and never more than in some square of 2 by 2, a dot off.
    surely, at_most = of(sums, 4, True).max(), of(of(sums, 1, False), 2, True)
    told = next(
        (
            re.search(r"as much as (\d+) % ink .*?\(300\): (.*) at (-?[\d.]+),(-?[\d.]+)", one)
            for one in said.get("notes", [])
            if "% ink" in one
        ),
        None,
    )
    if told is None:
        return [f"nothing is told of {surely:.0f} % ink"] if surely > 302 else []
    much, x, y = int(told[1]), float(told[3]), float(told[4])
    if much < surely - 2:
        return [f"{much} % ink, and there is {surely:.0f}"]
    if told[2] != "things printed over each other":  # one thing, whatever lies over it
        return (
            []
            if min(abs(much - one) for one in alone) < 2.1
            else [f"{much} % ink in one thing, and they have {[round(one) for one in alone]}"]
        )
    row, column = round(sums.shape[0] - y * 2), round(x * 2)
    there = at_most[max(0, row - 4) : row + 5, max(0, column - 4) : column + 5].max(initial=0)
    # MuPDF counts each ink in 255 steps, and rounds it down by up to two of them where something is seen through.
    return [f"{much} % ink at {x},{y}, and there is no more than {there:.0f}"] if much > there + 3.5 else []


KINDS = {"things": of_things, "white": of_white, "ink": of_ink}


def main():
    began = time.time()
    WORK.mkdir(exist_ok=True)
    pymupdf.TOOLS.set_aa_level(0)
    mupdf.fz_disable_icc()  # a grey is black ink alone, as a press has it
    if len(sys.argv) > 1:
        kind, seed, count = sys.argv[1], int(sys.argv[2]), int(sys.argv[3])
        numbers = [int(sys.argv[4])] if len(sys.argv) > 4 else range(count)
        path = WORK / (f"fact_{kind}_{seed}_{numbers[0]}.pdf" if len(sys.argv) > 4 else f"fact_{kind}_{seed}.pdf")
        with Server() as server:
            wrong = [
                f"{kind} {seed} {i}: {one}"
                for i in numbers
                for one in KINDS[kind](server, random.Random(f"{kind} {seed} {i}"), path)
            ]
            print(json.dumps({"wrong": wrong, "version": server.version}))
        return
    parts = side_by_side([(kind, seed, EACH[kind]) for kind in KINDS for seed in range(1, SEEDS + 1)], at_once=6)
    receipt(
        "facts",
        [one for part in parts for one in part["wrong"]],
        began,
        what="what check_pdf tells of the colours, lines, pictures, fonts, white and ink of random pages, held to what MuPDF draws",
        version=parts[0]["version"],
        against={"mupdf": pymupdf.mupdf_version},
        pages={kind: SEEDS * count for kind, count in EACH.items()},
    )


main()
