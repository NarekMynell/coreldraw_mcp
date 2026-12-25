# /// script
# requires-python = ">=3.12"
# dependencies = ["numpy", "pillow", "pymupdf"]
# ///
"""
What check_pdf says of random pages of which it is known from how they are made what ends where: a thing by itself that the cut
goes through (a round, a tip, a line as thin as a hair), what is printed by the lines a plotter cuts along, and two colours that
meet in a picture.

    uv run checks/crossings.py                      the pages the receipt counts
    uv run checks/crossings.py things 7 100         a hundred others of one kind, by a seed; or `cuts`, or `pictures`
    uv run checks/crossings.py things 7 100 12      the 12th of them alone, with all that is said of it
"""

import io
import json
import math
import random
import re
import sys
import time
import zlib

import numpy as np
from common import WORK, Server, pdf, receipt, side_by_side
from pages import PT, ellipse, path, polygon, said
from PIL import Image

PARTS = [("things", 1, 400), ("things", 2, 400), ("cuts", 3, 200), ("cuts", 4, 200), ("pictures", 5, 150), ("pictures", 6, 150)]
SIDES = ["left", "right", "bottom", "top"]
SAYS = {
    "what reaches the cut line": "ends",
    "past the cut line lies": "ends",
    "something thin lies": "ends",
    "something comes just to": "ends",
    "what goes past the cut line ends": "stops",
    "some of it goes past": "stops",
    "the edge of a pattern runs": "pattern",
    "something ends at the cut line": "may",
}
PLACE = r"(?:([\d.]+)(?: to ([\d.]+))? mm )?(left|right|bottom|top) (?:from|at) (-?\d+)(?: to (-?\d+))? mm(?:, (?:up to )?([\d.]+) mm (before|past) it)?"
RIM = "what is printed ends at a line that is cut along"
INKS = ["1 0 0 0", "0 1 1 0", "0 0 0 1", "0.7 0 1 0", "0 0.5 1 0", "0.9 0.8 0 0.1"]
LIGHTS = [(120, 20, 110), (110, 90, 60), (250, 230, 40)]  # none of them looks like one of those inks
GROUNDS = ["0.06 0 0.1 0", "0 0.1 0.2 0", "0.1 0 0 0", "0 0.2 0 0"]
CUTTING = ["CutContour", "cut", "Dieline", "Thru-Cut", "Stanzkontur", "KissCut", "Schneidlinie", "TrimLine", "PerfCutContour"]


class Page:
    """A page of so many mm with a bleed, drawn on in mm from the corner of its cut."""

    def __init__(self, rnd, wide, high, bleed):
        self.rnd, self.w, self.h, self.bleed = rnd, wide, high, bleed
        self.margin = bleed + rnd.choice([0, 0, 2, 7.5])
        self.words, self.objects, self.used = [], [b"", b"", b""], {}

    def named(self, kind, what):
        names = self.used.setdefault(kind, {})
        return "/" + names.setdefault(what, f"{kind[:2]}{len(names)}")

    def add(self, head, data):
        self.objects.append(f"<< {head} /Length {len(data)} >>\nstream\n".encode() + data + b"\nendstream")
        return f"{len(self.objects)} 0 R"

    def photo(self, colour):
        head = (
            "/Type /XObject /Subtype /Image /Width 40 /Height 40 /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /FlateDecode"
        )
        return self.add(head, zlib.compress(bytes(colour) * 40 * 40))

    def ink(self, name, line):
        way = "<< /FunctionType 2 /Domain [0 1] /N 1 /C0 [0 0 0 0] /C1 [0 1 0 0] >>"
        space = self.named("ColorSpace", f"[/Separation /{name.replace(' ', '#20')} /DeviceCMYK {way}]")
        return f"{space} {'CS 1 SCN' if line else 'cs 1 scn'}"

    def bytes(self):
        m, b = self.margin, self.bleed
        sheet = [0, 0, self.w + 2 * m, self.h + 2 * m]
        cut, bled = [m, m, m + self.w, m + self.h], [m - b, m - b, m + self.w + b, m + self.h + b]
        words = f"{said(PT, 0, 0, PT, m * PT, m * PT)} cm\n" + "\n".join(self.words)
        used = " ".join(
            f"/{kind} << {' '.join(f'/{n} {what}' for what, n in names.items())} >>" for kind, names in self.used.items()
        )
        content = self.add("/Filter /FlateDecode", zlib.compress(words.encode()))
        boxes = " ".join(
            f"/{name} [{said(*[one * PT for one in box])}]"
            for name, box in (("MediaBox", sheet), ("TrimBox", cut), ("BleedBox", bled))
        )
        self.objects[0] = b"<< /Type /Catalog /Pages 2 0 R >>"
        self.objects[1] = b"<< /Type /Pages /Count 1 /Kids [3 0 R] >>"
        self.objects[2] = f"<< /Type /Page /Parent 2 0 R {boxes} /Contents {content} /Resources << {used} >> >>".encode()
        return pdf(self.objects)


def told(answer):
    """Of each kind the places that are named: side, from, to, and how far past the cut, least and most."""
    places = []
    for one in answer.get("problems", []) + answer.get("notes", []):
        kind = next((kind for begins, kind in SAYS.items() if one.startswith(begins)), None)
        for past, most, side, low, high, off, way in re.findall(PLACE, one) if kind else []:
            far = float(past or off or 0) * (-1 if way == "before" else 1)
            places.append((kind, side, int(low), int(high or low), far, float(most or far)))
    return places


# ---------------------------------------------------------------- one thing by itself


def shapes(rnd):
    """What ends in a point or a round, or is as thin as a line, ending at 0,0 and lying below that: how it is drawn, and how wide and long it is."""
    a = rnd.choice([rnd.uniform(1, 5), rnd.uniform(5, 30)])
    what = rnd.choice(["disc", "oval", "tip", "diamond", "star", "pill", "bar", "line", "ring"])
    if what in ("disc", "ring"):
        inner = [ellipse(0, -a, a * 0.6, a * 0.6, True)] if what == "ring" else []
        return [ellipse(0, -a, a, a, False), *inner], None, a, 2 * a
    if what == "oval":
        b = a * rnd.uniform(0.4, 2.5)
        return [ellipse(0, -b, a, b, False)], None, a, 2 * b
    if what in ("tip", "diamond"):
        b = a * rnd.uniform(0.5, 2)
        corners = [(0, 0), (a, -b), (-a, -b)] if what == "tip" else [(0, 0), (a, -b), (0, -2 * b), (-a, -b)]
        return [polygon(corners)], None, a, b if what == "tip" else 2 * b
    if what == "star":
        points = [(i * math.pi / 4, a * (1 if i % 2 == 0 else 0.4)) for i in range(8)]
        return [polygon([(r * math.sin(t), r * math.cos(t) - a) for t, r in points])], None, a, 2 * a
    if what == "pill":
        k, half = 0.5522847498, min(a, 6)
        round_ = [(-half, -half + k * half), (-k * half, 0), (0, 0)], [(k * half, 0), (half, -half + k * half), (half, -half)]
        return (
            [
                [
                    ("m", [(-half, -40)]),
                    ("l", [(-half, -half)]),
                    ("c", round_[0]),
                    ("c", round_[1]),
                    ("l", [(half, -40)]),
                    ("h", []),
                ]
            ],
            None,
            half,
            40,
        )
    if what == "bar":
        half = rnd.uniform(0.05, 0.45)
        return [polygon([(-half, 0), (half, 0), (half, -30), (-half, -30)])], None, half, 30
    width, cap = rnd.uniform(0.1, 0.9), rnd.choice([0, 1, 2])
    return [[("m", [(0, -30)]), ("l", [(0, -width / 2 if cap else 0)])]], (width, cap), width / 2, 30


def laid(page, side, at, past, x, y):
    """Where a point of a thing goes that ends so far past the cut of a side: x along the side, y out of the page."""
    if side < 2:
        return (-past - y, at + x) if side == 0 else (page.w + past + y, at + x)
    return (at + x, -past - y) if side == 2 else (at + x, page.h + past + y)


def of_things(rnd):
    """A page with a thing or two that end near the cut line, and what is to be told: side, from, to, how far past."""
    bleed = rnd.choice([3, 3, 3, 2, 5, 1, rnd.uniform(0.25, 0.5)])
    page = Page(rnd, round(rnd.uniform(90, 200), 1), round(rnd.uniform(90, 200), 1), bleed)
    asked = rnd.choice([None, bleed])
    far = min(asked or 3, bleed)
    if rnd.random() < 0.4:
        page.words.append(f"{rnd.choice(GROUNDS)} k {said(-bleed, -bleed, page.w + 2 * bleed, page.h + 2 * bleed)} re f")
    known = []
    for side in rnd.sample(range(4), rnd.choice([1, 1, 2])):
        along, across = (page.h, page.w) if side < 2 else (page.w, page.h)
        contours, pen, half, long = shapes(rnd)
        while long > across - 5:  # it would come to the side across the page too
            contours, pen, half, long = shapes(rnd)
        # Where nobody can say whether it is there or a hair farther is left out; and what lies mostly past the cut is strewn.
        while True:
            past = rnd.choice(
                [0, rnd.uniform(-1.5, -0.2), rnd.uniform(-0.04, 0.04), rnd.uniform(0.15, far), rnd.uniform(far, far + 2)]
            )
            if not (far - min(0.2, far / 4) - 0.06 < past < far + 0.01) and past < 0.45 * long:
                break
        at = rnd.uniform(max(half + 1, 32), along - max(half + 1, 32))
        words = path(
            [(word, [laid(page, side, at, past, *point) for point in points]) for contour in contours for word, points in contour]
        )
        ink = rnd.choice(INKS)
        drawn = f"{ink} k {words} f"
        if pen:
            drawn = f"{ink} K {said(pen[0])} w {pen[1]} J {words} S"
        elif rnd.random() < 0.2:
            drawn += f" {said(page.w / 2, page.h / 2, 5, 5)} re f"
        how = rnd.choice(["plain", "plain", "framed", "form", "clear", "frame"])
        if how == "frame" and not pen:  # a photo or a colour that lies in it, as in a PowerClip
            what = f"{ink} k {said(-20, -20, page.w + 40, page.h + 40)} re f"
            if rnd.random() < 0.5:
                photo = page.named("XObject", page.photo(rnd.choice(LIGHTS)))
                what = f"{said(page.w + 40, 0, 0, page.h + 40, -20, -20)} cm {photo} Do"
            drawn = f"{words} W n {what}"
        elif how == "framed":
            drawn = f"{said(-20, -20, page.w + 40, page.h + 40)} re W n {drawn}"
        elif how == "clear":
            drawn = page.named("ExtGState", "<< /ca 0.6 /CA 0.6 >>") + " gs " + drawn
        elif how == "form":
            turned = f"0 1 -1 0 {said(page.w)} 0"  # it lies on its side in there, and is laid back
            head = f"/Type /XObject /Subtype /Form /BBox [-60 -60 {said(page.h + 60, page.w + 60)}] /Matrix [{turned}]"
            back = f"0 -1 1 0 0 {said(page.w)} cm"
            drawn = page.named("XObject", page.add(head, f"{back} {drawn}".encode())) + " Do"
        page.words.append(f"q {drawn} Q")
        known.append((SIDES[side], at - half, at + half, past))
    call = {"bleed": bleed, "size": f"{page.w}x{page.h}"} if asked else {}

    def wrong(answer):
        places, found = told(answer), []
        for side, low, high, past in known:
            here = [one for one in places if one[1] == side]
            is_told = -0.05 <= past < far - min(0.2, far / 4)
            if not is_told:
                found += [f"{side}, {past:.2f} mm past: told as {one}" for one in here]
                continue
            fits = [
                one
                for one in here
                if one[2] >= low - 1
                and one[3] <= high + 1
                and one[4] - 0.11 <= past <= one[5] + 0.11
                and one[0] in ("ends", "stops")
            ]
            if not fits:
                found.append(f"{side} from {low:.1f} to {high:.1f}, {past:.2f} mm past: told as {here}")
        there = {side for side, *_ in known}
        return found + [f"nothing ends there: {one}" for one in places if one[1] not in there]

    return page, call, wrong


# ---------------------------------------------------------------- lines that are cut along


def offset(points, by):
    """The same round, so many mm larger on every side: each side moved out, with a corner more where two meet."""
    moved = []
    for i, (x0, y0) in enumerate(points):
        x1, y1 = points[(i + 1) % len(points)]
        long = math.hypot(x1 - x0, y1 - y0)
        out = (y1 - y0) / long * by, (x0 - x1) / long * by
        moved += [(x0 + out[0], y0 + out[1]), (x1 + out[0], y1 + out[1])]
    return moved


def sticker(rnd):
    """The corners of one, against the clock round 0,0, with none that goes in."""
    what, a, b = rnd.choice(["round", "box", "many", "card"]), rnd.uniform(9, 24), rnd.uniform(9, 24)
    if what == "round":
        return [(a * math.cos(t * math.pi / 90), b * math.sin(t * math.pi / 90)) for t in range(180)]
    if what == "box":
        return [(-a, -b), (a, -b), (a, b), (-a, b)]
    if what == "many":
        sides = rnd.randint(3, 8)
        return [
            (a * math.cos((i + 0.3) * 2 * math.pi / sides), a * math.sin((i + 0.3) * 2 * math.pi / sides)) for i in range(sides)
        ]
    r = min(a, b) * rnd.uniform(0.1, 0.9)
    corners = [(a - r, b - r, 0), (r - a, b - r, 90), (r - a, r - b, 180), (a - r, r - b, 270)]
    return [
        (x + r * math.cos(math.radians(at + t)), y + r * math.sin(math.radians(at + t)))
        for x, y, at in corners
        for t in range(0, 91, 3)
    ]


def of_cuts(rnd):
    """A sheet of stickers, what is printed on some of which ends by the line that is cut along, and which these are."""
    across, up = rnd.randint(1, 4), rnd.randint(1, 3)
    page = Page(rnd, 60.0 * across, 60.0 * up, rnd.choice([0, 3]))
    name, width, seen, lines = rnd.choice(CUTTING), rnd.choice([0.1, 0.25, 0.5]), [], []
    common = rnd.random() < 0.2  # one ground under all of them
    under, *inks = rnd.sample(INKS, len(INKS))
    if common:
        page.words.append(f"{under} k {said(-page.bleed, -page.bleed, page.w + 2 * page.bleed, page.h + 2 * page.bleed)} re f")
    for i in range(across * up):
        x, y = 30 + 60 * (i % across), 30 + 60 * (i // across)
        round_ = [(x + a, y + b) for a, b in sticker(rnd)]
        by = rnd.choice([3, 2, 1.1, 1.5, 0, 0, rnd.uniform(-0.3, 0.3), rnd.uniform(0.35, 0.8), rnd.uniform(-3, -0.8)])
        if common and by > 0.8:
            by = 0
        ground, how = path(polygon(offset(round_, by))), rnd.choice(["plain", "plain", "picture", "gradient", "on another"])
        if how == "on another" and not common:
            page.words.append(f"0 0 0 0.35 k {said(x - 29, y - 29, 58, 58)} re f")
        if how == "picture":
            photo = page.named("XObject", page.photo(rnd.choice(LIGHTS)))
            drawn = f"{ground} W n {said(60, 0, 0, 60, x - 30, y - 30)} cm {photo} Do"
        elif how == "gradient":
            ends = "/C0 [0.9 0.3 0.1] /C1 [0.2 0.1 0.6]"
            way = f"<< /ShadingType 2 /ColorSpace /DeviceRGB /Coords [{said(x - 30, y, x + 30, y)}] /Extend [true true]"
            way += f" /Function << /FunctionType 2 /Domain [0 1] {ends} /N 1 >> >>"
            drawn = f"{ground} W n {page.named('Shading', way)} sh"
        else:
            drawn = f"{rnd.choice(inks)} k {ground} f"
        page.words.append(f"q {drawn} Q")
        # Set back from the line all round, on one ground, it is a design with a border.
        seen.append((x, y, by <= 0.8 and by > -0.8, round_))
        lines.append(path(polygon(round_)) if rnd.random() < 0.7 else path([*polygon(round_)[:-1], ("l", [round_[0]])]))
    dashed = "[2 1] 0 d " if rnd.random() < 0.15 else ""
    ink = page.ink(name, True)
    if rnd.random() < 0.5:
        page.words.append(f"q {ink} {said(width)} w {dashed}{' '.join(lines)} S Q")
    else:
        page.words += [f"q {ink} {said(width)} w {dashed}{one} S Q" for one in lines]

    def wrong(answer):
        says = [one for one in answer.get("problems", []) if one.startswith(RIM)]
        text = says[0].split(": ")[-1] if says else ""
        named = {(int(a), int(b)) for a, b in re.findall(r"at (-?\d+),(-?\d+)", text)}
        more = int((re.findall(r" and (\d+) more", text) or [0])[0])
        # They are told by the middle of the box round them.
        middle = {}
        for x, y, is_bad, round_ in seen:
            xs, ys = zip(*round_, strict=True)
            middle[round((min(xs) + max(xs)) / 2), round((min(ys) + max(ys)) / 2)] = is_bad
        bad = {at for at, is_bad in middle.items() if is_bad}

        def is_near(one, others):
            return any(abs(one[0] - other[0]) <= 1 and abs(one[1] - other[1]) <= 1 for other in others)

        found = [f"told, and it goes on: {one}" for one in named if not is_near(one, bad)]
        if len(named) + more != len(bad):
            found.append(
                f"{len(named) + more} are told of {len(bad)}: not {[one for one in bad if not is_near(one, named)][: 99 if not more else 0]}"
            )
        return found

    return page, {}, wrong


# ---------------------------------------------------------------- two colours in a picture


def of_pictures(rnd):
    """A page that is one picture, one colour of which turns into another by the cut on some of its sides, and where."""
    bleed = rnd.choice([3, 3, 5])
    page = Page(rnd, round(rnd.uniform(60, 110), 1), round(rnd.uniform(60, 110), 1), bleed)
    page.margin = bleed
    dpi = rnd.choice([100, 150, 200, 250, 300, rnd.uniform(100, 300)])
    wide, high = (round((long + 2 * bleed) / 25.4 * dpi) for long in (page.w, page.h))
    fine = wide / (page.w + 2 * bleed), high / (page.h + 2 * bleed)  # dots a mm
    while True:
        one, other = (np.array([rnd.choice([0, 0.2, 0.5, 0.8, 1, rnd.random()]) for _ in range(3)]) for _ in range(2))
        if np.abs(one - other).sum() > 0.35 and one.min() < 0.9 and not 0.93 < other.min() < 0.99:
            break
    if rnd.random() < 0.25:
        other = np.ones(3)
    # How far past the cut the one ends on each side; all the way out on some.
    pasts = [rnd.choice([bleed, 0, rnd.uniform(-0.3, 0.3), rnd.uniform(-4, -0.8), rnd.uniform(0.8, bleed - 0.5)]) for _ in SIDES]
    dots = np.empty((high, wide, 3))
    dots[:] = other
    columns = [round((bleed - pasts[0]) * fine[0]), wide - round((bleed - pasts[1]) * fine[0])]
    rows = [round((bleed - pasts[3]) * fine[1]), high - round((bleed - pasts[2]) * fine[1])]
    dots[rows[0] : rows[1], columns[0] : columns[1]] = one
    pasts = [
        bleed - columns[0] / fine[0],
        bleed - (wide - columns[1]) / fine[0],
        bleed - (high - rows[1]) / fine[1],
        bleed - rows[0] / fine[1],
    ]
    whole = Image.fromarray((dots * 255).round().astype(np.uint8))
    head = f"/Type /XObject /Subtype /Image /Width {wide} /Height {high} /ColorSpace /DeviceRGB /BitsPerComponent 8"
    if rnd.random() < 0.5:
        packed = io.BytesIO()
        whole.save(packed, "JPEG", quality=rnd.choice([85, 95]), subsampling=0)
        data = page.add(f"{head} /Filter /DCTDecode", packed.getvalue())
    else:
        data = page.add(f"{head} /Filter /FlateDecode", zlib.compress(whole.tobytes(), 1))
    where = said(page.w + 2 * bleed, 0, 0, page.h + 2 * bleed, -bleed, -bleed)
    page.words.append(f"q {where} cm {page.named('XObject', data)} Do Q")

    def wrong(answer):
        places, found = told(answer), []
        is_white, square = other.min() > 0.99, 8 / min(fine)  # what the check looks at at once
        for side, name in enumerate(SIDES):
            here, past = [one for one in places if one[1] == name], pasts[side]
            # What of the side lies in the picture's middle.
            ends = (pasts[2], pasts[3]) if side < 2 else (pasts[0], pasts[1])
            low, high = max(0, -ends[0]), (page.h if side < 2 else page.w) + min(0, ends[1])
            if abs(past) <= 0.35:
                if not any(one[0] == "ends" and one[2] <= low + 5 and one[3] >= high - 5 for one in here):
                    found.append(f"{name}, {past:.2f} mm past: told as {here}")
            elif abs(past) > 0.6 and not (is_white and past > 0) and here:
                found.append(f"{name}, {past:.2f} mm past: told as {here}")
            elif is_white and 0.8 <= past <= min(3, bleed) - max(0.5, 2 * square) and not any(one[0] == "stops" for one in here):
                found.append(f"{name}, white {past:.2f} mm past: told as {here}")
        return found

    return page, {}, wrong


KINDS = {"things": of_things, "cuts": of_cuts, "pictures": of_pictures}


def looked_at(server, kind, seed, number, aloud=False):
    page, call, wrong = KINDS[kind](random.Random(f"{kind} {seed} {number}"))
    file = WORK / f"{kind}_{seed}_{number if aloud else 'now'}.pdf"
    file.write_bytes(page.bytes())
    answer = server.call("check_pdf", path=str(file), **call)
    if aloud:
        print(file, json.dumps(answer, indent=1, ensure_ascii=False), sep="\n")
    return [answer["refused"]] if "refused" in answer else wrong(answer)


def main():
    began = time.time()
    WORK.mkdir(exist_ok=True)
    if len(sys.argv) > 4:
        with Server() as server:
            print(*looked_at(server, sys.argv[1], int(sys.argv[2]), int(sys.argv[4]), aloud=True), sep="\n")
    elif len(sys.argv) > 1:
        kind, seed, count = sys.argv[1], int(sys.argv[2]), int(sys.argv[3])
        with Server() as server:
            wrong = [f"{kind} {seed} {number}: {one}" for number in range(count) for one in looked_at(server, kind, seed, number)]
            print(json.dumps({"wrong": wrong, "version": server.version}))
    else:
        parts = side_by_side(PARTS)
        receipt(
            "crossings",
            [one for part in parts for one in part["wrong"]],
            began,
            what="what check_pdf says of random pages of which it is known what ends where: things, lines that are cut along, pictures",
            version=parts[0]["version"],
            pages={kind: sum(count for one, _, count in PARTS if one == kind) for kind in KINDS},
        )


main()
