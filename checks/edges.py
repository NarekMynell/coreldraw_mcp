# /// script
# requires-python = ">=3.12"
# dependencies = ["numpy", "pillow", "pymupdf", "pypdfium2"]
# ///
"""
What check_pdf says of the cut line of random pages, against how two other programs, MuPDF and PDFium, draw them.

    uv run checks/edges.py                      the pages the receipt counts
    uv run checks/edges.py drawn 7 100          a hundred others, by a seed; `flat`: each made one picture
    uv run checks/edges.py drawn 7 100 42       the 42nd of them alone, with all that is said of it

Only what is wrong by both programs counts, the same thing on the same side: where these differ from one another nobody knows.
"""

import json
import math
import random
import re
import sys
import time

import numpy as np
import pymupdf
import pypdfium2 as pdfium
from common import WORK, Server, receipt, side_by_side
from pages import BLEED, FINE, FOR_TONES, PT, Flat, Pdf, Scene, dots, ellipse, every, has_ink, sides

# Ways of mixing that may make one color of two others, whatever a thing's own is: these want another one to tell them apart.
WANT_THREE = [*FOR_TONES, "Darken", "Lighten"]

PARTS = [("drawn", seed, 55) for seed in range(1, 9)] + [("flat", seed, 110) for seed in range(9, 13)]
PROBLEMS = {
    "what reaches the cut line": "ends",
    "past the cut line lies": "changes",
    "something thin lies": "line",
    "what goes past the cut line ends": "short",
}
NOTES = {
    "some of it goes past": "stops",
    "something comes just to": "touches",
    "the edge of a pattern runs": "pattern",
    "something ends at the cut line": "may change",
}
# Of a page that doesn't say it has a bleed, and may have none, all of it is noted, and the first in other words.
UNNAMED = {**PROBLEMS, **NOTES, "it has no bleed, and what": "ends"}
UNNAMED_YET = "it doesn't say that it has a bleed"
SIDES = ["left", "right", "bottom", "top"]
PLACE = r"(?:([\d.]+)(?: to ([\d.]+))? mm )?(left|right|bottom|top) (?:from|at) (-?\d+)(?: to (-?\d+))? mm"

pymupdf.TOOLS.set_aa_level(0)
pymupdf.TOOLS.set_icc(False)
pymupdf.TOOLS.mupdf_display_errors(False)
pymupdf.TOOLS.mupdf_display_warnings(False)


def told(answer, is_named=True):
    """
    What is said of the cut line: of each kind (side, from, to, how far past it) in mm; and the kinds of which only the worst are
    named. `is_named`: the page says that it has a bleed.
    """
    places, cut = {}, set()
    for says, begin in (
        (answer.get("problems", []), PROBLEMS if is_named else {}),
        (answer.get("notes", []), NOTES if is_named else UNNAMED),
    ):
        for one in says:
            for begins, kind in begin.items():
                if one.startswith(begins):
                    for past, most, side, low, high in re.findall(PLACE, one):
                        far = (float(past), float(most or past)) if past else None
                        places.setdefault(kind, []).append((SIDES.index(side), int(low), int(high or low), far))
                    if re.search(r" and \d+ more", one):
                        cut.add(kind)
    return places, cut


def reach(part):
    """The box a thing lies in, as large as it may be: from x, y to x, y."""
    if "parts" in part:
        boxes = [reach(one) for one in part["parts"]]
        points = [(box[i], box[i + 1]) for box in boxes for i in (0, 2)]
    elif "outline" in part:
        points = [one for _, points in part["outline"][0] for one in points]
    else:
        a, b, c, d, x, y = part["at"]
        points = [(x + i * a + j * c, y + i * b + j * d) for i in (0, 1) for j in (0, 1)]
    more = 5 * part.get("width", 0) + 0.25  # a corner of a line goes out no farther than that; and the check looks so often
    x, y = zip(*points, strict=True)
    return min(x) - more, min(y) - more, max(x) + more, max(y) + more


def curves(parts):
    """
    Points close together along all that is bent in what a page is drawn with: outlines, frames and masks where there is
    something in them, the round ends of lines.
    """
    found = []
    for part in parts:
        mine = [{"kind": "frame", "frames": [], "outline": one} for one in part["frames"]]
        frames = curves(mine) + (curves(part["mask"]["parts"]) if part.get("mask") else [])
        found += held(frames, reach(part))
        bows = curves(part.get("parts", []))  # of what it is made of, or its own
        outlines = [part["outline"][0]] if "outline" in part else []
        if "circles" in part:
            outlines += [ellipse(x, y, size, size, False) for x, y, size in (part["circles"][:3], part["circles"][3:]) if size]
        if part.get("way") == "mesh" and part["mesh"] > 5 and part["bow"]:
            outlines += [[("m", side[:1]), ("c", side[1:])] for side in sides(part)]
        half = part["width"] / 2 if part["kind"] == "line" else 0
        for outline in outlines:
            aside = [half, -half, *([0] if "fill" in part else [])] if half else [0]
            here = None
            for word, points in outline:
                if word == "c":
                    t = np.linspace(0, 1, 6000)[:, None]
                    a, b, c, d = (np.array(one, float) for one in [here, *points])
                    on = (1 - t) ** 3 * a + 3 * (1 - t) ** 2 * t * b + 3 * (1 - t) * t**2 * c + t**3 * d
                    way = np.gradient(on, axis=0)
                    way /= np.maximum(np.hypot(*way.T), 1e-12)[:, None]
                    bows += [on + by * way[:, ::-1] * [1, -1] for by in aside]
                here = points[-1] if points else here
        if half and 1 in (part["cap"], part["join"]):
            round_ = np.linspace(0, 2 * math.pi, 6000)
            on = half * np.stack([np.cos(round_), np.sin(round_)], 1)
            bows += [on + points[-1] for word, points in part["outline"][0] if points and word != "c"]
        for frame in mine:
            bows = held(bows, reach(frame))
        found += bows
    return found


def held(lines, box):
    """Those of the points of some lines that a box holds."""
    x0, y0, x1, y1 = box
    return [one[(one[:, 0] >= x0) & (one[:, 0] <= x1) & (one[:, 1] >= y0) & (one[:, 1] <= y1)] for one in lines]


def bent(scene, deep):
    """
    Where bends pass along each side as it is shown, laid out as `strips` is: between the middle of a dot and that of the next
    one farther out.
    """
    points = np.concatenate([*curves(scene.parts), np.full((1, 2), 1e6)])
    (x, y), w, h = points.T, scene.w, scene.h
    x, y = {0: (x, y), 90: (y, w - x), 180: (w - x, h - y), 270: (h - y, x)}[scene.turn]
    if scene.turn in (90, 270):
        w, h = h, w
    sides = []
    for along, past, long in ((y, -x, h), (y, x - w, h), (x, -y, w), (x, y - h, w)):
        there = np.zeros((round(long * FINE), round((deep + BLEED) * FINE)), bool)
        r, c = np.floor(along * FINE).astype(int), np.floor((past + deep) * FINE - 0.5).astype(int)
        inside = (r >= 0) & (r < there.shape[0]) & (c >= 0) & (c < there.shape[1])
        there[r[inside], c[inside]] = True
        sides.append(there)
    return sides


def pictured(scene, real):
    """
    Where pictures may lie along each side; where they are in one colour as far round as the check looks: it knows only the means
    of squares of 8 dots, and two pictures that meet are as alike to it as what lies round these is; and where two may meet.
    """
    ways = {0: ((1, 0), (0, 1)), 90: ((0, 1), (-1, 0)), 180: ((-1, 0), (0, -1)), 270: ((0, -1), (1, 0))}
    turned = np.array(ways[scene.turn], float)
    middle = np.array([scene.w, scene.h]) / 2
    wide, high = np.abs(turned @ (2 * middle))
    found = []
    for side, colours in enumerate(real):
        along = (np.arange(colours.shape[0]) + 0.5) / FINE
        there, even = np.zeros(len(along), bool), np.ones(len(along), bool)
        inside, past, one_ends = (np.zeros(len(along), bool) for _ in range(3))
        for part in every(scene.parts):
            if "blocks" not in part:
                continue
            a, b, c, d, x, y = part["at"]
            square = max(mm for _, mm in dots(part)) + 0.1
            into = np.linalg.pinv(turned @ np.array([[a, c], [b, d]], float))
            corner = turned @ (np.array([x, y]) - middle) + [wide / 2, high / 2]
            margin = np.abs(into).sum(1) * 0.3
            lies = []
            for depth in np.linspace(-0.6, 0.6, 13):
                edge = np.full(len(along), depth)
                at = {0: (-edge, along), 1: (wide + edge, along), 2: (along, -edge), 3: (along, high + edge)}[side]
                places = into @ (np.stack(at) - corner[:, None])
                lies.append(((places >= -margin[:, None]) & (places <= 1 + margin[:, None])).all(0))
            here = np.logical_or.reduce(lies)
            there, inside, past = there | here, inside | lies[0], past | lies[-1]
            one_ends |= lies[0] ^ lies[-1]
            n, cut = math.ceil(square * FINE), round(INSIDE * FINE)
            for rows in (slice(cut - n, cut), slice(cut, cut + n)) if n <= cut else ():
                most, least = colours[:, rows].max(1), colours[:, rows].min(1)
                most, least = (np.pad(one, ((n, n), (0, 0)), mode="edge") for one in (most, least))
                windows = [np.lib.stride_tricks.sliding_window_view(one, 2 * n + 1, axis=0) for one in (most, least)]
                even &= ~here | ((windows[0].max(-1) - windows[1].min(-1)).sum(-1) < 0.1)
            if n > cut:
                even &= ~here
        found.append((there, even, one_ends & inside & past))
    return found


def grown(there, along, across):
    """The same with so many dots more on every side."""
    more = there.copy()
    for i in range(-along, along + 1):
        for j in range(-across, across + 1):
            more |= np.roll(there, (i, j), (0, 1))
    return more


def strips(scene, data, deep, google=False):
    """The colours along each side as it is shown: [side][along][past], from `deep` mm inside the cut to the bleed's edge."""
    if google:
        document = pdfium.PdfDocument(data)
        page = document[0]
        way = {"no_smoothpath": True, "no_smoothimage": True, "may_draw_forms": False, "rev_byteorder": True}
        whole = page.render(scale=FINE / PT, force_bitmap_format=pdfium.raw.FPDFBitmap_BGRx, **way).to_numpy()[..., :3].copy()
        page.close()
        document.close()
    else:
        document = pymupdf.open("pdf", data)
        shown = document[0].get_displaylist()
    (wide, high), (x, y) = scene.sheet, scene.off
    left, top, right, bottom = x, high - y - scene.h, x + scene.w, high - y  # from the top left corner
    if scene.turn == 90:
        left, top, right, bottom = high - bottom, left, high - top, right
    elif scene.turn == 180:
        left, top, right, bottom = wide - right, high - bottom, wide - left, high - top
    elif scene.turn == 270:
        left, top, right, bottom = top, wide - right, bottom, wide - left
    boxes = [
        (left - BLEED, top, left + deep, bottom),
        (right - deep, top, right + BLEED, bottom),
        (left, bottom - deep, right, bottom + BLEED),
        (left, top - BLEED, right, top + deep),
    ]
    along = [
        lambda dots: dots[::-1, ::-1],
        lambda dots: dots[::-1],
        lambda dots: dots.transpose(1, 0, 2),
        lambda dots: dots.transpose(1, 0, 2)[:, ::-1],
    ]
    seen = []
    for box, turned in zip(boxes, along, strict=True):
        x0, y0, x1, y1 = (round(one * FINE) for one in box)
        if google:
            dots = whole[y0:y1, x0:x1]
        else:
            clip, how = pymupdf.Rect(*[one / FINE * PT for one in (x0, y0, x1, y1)]), pymupdf.Matrix(FINE / PT, FINE / PT)
            drawn = shown.get_pixmap(matrix=how, colorspace=pymupdf.csRGB, alpha=False, clip=clip)
            if (drawn.width, drawn.height) != (x1 - x0, y1 - y0):
                raise SystemExit(f"{drawn.irect} is not {(x0, y0, x1, y1)}")
            dots = np.frombuffer(drawn.samples, np.uint8).reshape(drawn.height, drawn.width, 3)
        seen.append(turned(dots).astype(np.float32) / 255)
    return seen


def own_strips(scene, google=False):
    """The same of what each thing looks like in a colour of its own, and in the opposite one, and in another where it takes that."""
    ways = (1, 2, 3) if any(one["blend"] in WANT_THREE for one in every(scene.parts)) else (1, 2)
    seen = [strips(scene, Pdf(scene, apart=way, judged=True).bytes(), INSIDE, google) for way in ways]
    return [np.concatenate(side, -1) for side in zip(*seen, strict=True)]


def white(dots):
    return dots.min(-1) >= 0.98


def apart(one, other):
    return np.abs(one - other).sum(-1)


def near(long, shift, alike):
    """Of each place along: whether alike(place, other) holds there, or no farther than `shift` dots aside."""
    here = np.arange(long)
    found = alike(here, here).copy()
    left = np.flatnonzero(~found)
    if len(left):
        there = left[:, None] + np.arange(-shift, shift + 1)[None, :]
        inside = (there >= 0) & (there < long)
        found[left] = (alike(np.broadcast_to(left[:, None], there.shape), there.clip(0, long - 1)) & inside).any(1)
    return found


def filled(places, among):
    """Each stretch of `among` that has any of those places in it, all of it."""
    stretch = np.cumsum(~among)
    return among & np.isin(stretch, stretch[places & among])


INSIDE = 0.7  # mm looked at inside the cut


def lasting(places, least):
    """Of places those with so many mm of them one beside the other, no farther than 2 mm apart."""
    left = np.zeros_like(places)
    for low, high in stretches(places, 2, 0):
        there = slice(round(low * FINE), round(high * FINE))
        if places[there].sum() / FINE >= least:
            left[there] = places[there]
    return left


def judged(real, own, bends, pictures, surely):
    """
    What is wrong at each place along a side, by kind, as it is drawn (`real`) and with each thing in a colour of its own
    (`own`): what is surely so has to be told, and nothing may be told that isn't perhaps so. Where bends only touch a line
    nothing ends, unless they run along it for 20 mm. And how far past the cut what goes past it ends. `pictures`: where any
    lie by the cut, where in one colour, and where two may meet.
    """
    long = real.shape[0]
    bends, long_bend = (grown(bends, 2, 1), 26) if surely else (grown(bends, 1, 0), 10)

    def row(mm):
        return round((mm + INSIDE) * FINE)

    def differ(i, j, r, q):
        looks, things = apart(real[i, r], real[j, q]), apart(own[i, r], own[j, q])
        paper = white(real[i, r]) ^ white(real[j, q])
        if surely:
            return np.where(paper, looks >= 0.25, looks >= 0.45) & (things >= 0.08)
        return np.where(paper, looks > 0.03, looks > 0.1) & (things > 0.02)

    first, last = (row(-0.4), row(0.4)) if surely else (row(-0.6), row(0.6) - 1)
    bend = 1.4 if surely else 0.6  # how aslant something may go on
    broken, others, touched, direct = (np.zeros(long, bool) for _ in range(4))
    each = np.arange(long)

    def parted(r, aside, q=None):
        """Where what is seen doesn't go on in the next row, nor so little aside; perhaps all that doesn't go on straight on beside it."""
        q = q or r + 1
        there = ~near(long, max(1, math.ceil(aside * bend)), lambda i, j: ~differ(i, j, r, q))
        return there if surely else filled(there, differ(each, each, r, q))

    for r in range(first, last):
        breaks = parted(r, 19)
        if surely:  # what a picture shows may end a hair before that itself does
            breaks &= apart(real[:, r - 2], real[:, r]) < 0.05
            direct |= breaks & white(real[:, r + 1])
        else:  # and then both are one
            breaks |= parted(r, 19, r + 2)
        broken |= breaks & ~bends[:, r]
        touched |= breaks & bends[:, r]
        if not surely:
            others |= ~near(long, math.ceil(19 * bend), lambda i, j, r=r: apart(own[i, r], own[j, r + 1]) <= 0.02)
    broken |= lasting(touched, long_bend) if surely else touched & lasting(touched | broken, long_bend)
    if surely:
        inside, past = real[:, first], real[:, last]
        steady = broken & (white(inside) == white(real[:, row(-0.6)]))
        for one, rows in ((inside, range(row(-0.6), first)), (past, range(last + 1, row(0.55) + 1))):
            steady &= np.logical_and.reduce([apart(one, real[:, r]) < 0.05 for r in rows])
        change = steady & differ(each, each, first, last)
        # Nothing on these pages is thinner than two dots: one alone is what both programs draw where a mask ends on the very edge
        # of what it hides.
        thin = np.sum([apart(inside, real[:, r]) >= 0.25 for r in range(first + 1, last)], 0) >= 2
        wrong = {
            "ends": change & ~white(inside) & white(past) & (direct & ~pictures[2] | pictures[1]),
            "changes": change & ~white(past) & pictures[1],
            "line": steady & (apart(inside, past) <= 0.1) & thin & pictures[1],
        }
    else:
        # What is seen half a mm on either side may be told a dot or two farther on, and as it is a hair nearer or farther.
        ends, changes, line = (np.zeros(long, bool) for _ in range(3))
        for r in range(row(-0.6), row(-0.4) + 1):
            for q in range(row(0.4), row(0.6)):
                one, other = real[:, r], real[:, q]
                ends |= ~white(one) & white(other)
                changes |= differ(each, each, r, q) & ~white(other)
                line |= (apart(one, other) < 0.45) | (apart(own[:, r], own[:, q]) < 0.05)
        about = {"ends": ends, "changes": changes, "line": line | pictures[0]}
        wrong = {kind: broken & near(long, 3, lambda i, j, what=what: what[j]) for kind, what in about.items()}
        wrong["may change"] = others | broken
        wrong["pattern"] = broken
        # In a few mm what ends straight can't be told from a bend that passes a dot away.
        wrong.update({"any " + kind: touched & near(long, 3, lambda i, j, what=what: what[j]) for kind, what in about.items()})

    # What goes past the cut and ends in the bleed: color here, paper there, and nothing alike near. The check looks there every
    # 0.25 mm, and takes what ends between two of its lines for a bend where any passes there. Of several ends it is the first
    # that has mostly paper after it.
    goes, touched, edge, far = np.zeros(long, bool), np.zeros(long, bool), real.shape[1] - 1, np.zeros(real.shape[:2], bool)
    out = white(real)[:, : row(BLEED - 0.2)]
    after = np.cumsum(out[:, ::-1], 1)[:, ::-1] / np.arange(out.shape[1], 0, -1)  # how much is paper from there on
    known = np.zeros(long, bool)
    bends = grown(bends, 0, 4) if surely else bends
    shift = max(1, math.ceil(5.7 * bend))
    for r in range(*((row(0.6), row(BLEED - 0.3)) if surely else (row(0.4), row(BLEED - 0.05) - 1))):
        here, paper = ~white(real[:, r]), white(real[:, r + 1])
        if surely:  # no thin line that only lies there, nor a thin white one
            here &= apart(real[:, r], real[:, r - 6]) < 0.05
            paper &= white(real[:, min(r + 7, edge)])
        ends = here & paper & parted(r, 5.7)
        if not surely:  # what a picture's soft edge hides is seen where it is in one colour
            soft = near(long, shift, lambda i, j, r=r: apart(own[i, r], own[j, r + 1]) <= 0.02)
            ends |= ~white(real[:, r - 4]) & white(real[:, min(r + 6, edge)]) & ~soft
        if surely:  # what looks the same so little aside may be an edge that runs aslant between two of the check's lines
            ends &= ~near(long, round(5.7 * 0.25 * FINE), lambda i, j, r=r: apart(real[i, r], real[j, r + 1]) < 0.35)
        goes |= ends & ~bends[:, r]
        touched |= ends & bends[:, r]
        if surely and r + 1 < out.shape[1]:
            far[ends & ~known] = False
            far[ends & ~known, r] = True
            far[ends & (after[:, r + 1] > 0.35) & (after[:, r + 1] < 0.65)] = False  # it may be either
            known |= ends & (after[:, r + 1] > 0.35)
        elif not surely:
            far[ends, r] = True
    goes |= lasting(touched, long_bend)
    # Where something is seen again by the bleed's edge nothing is missing there.
    empty = [white(real[:, row(BLEED - mm)]) for mm in (0.3, 0.25, 0.2, 0.15, 0.1)]
    empty = np.logical_and.reduce(empty) if surely else np.logical_or.reduce(empty)
    if surely:
        empty &= np.logical_and.reduce([~white(real[:, row(mm)]) for mm in (0.4, 0.5, 0.6)])
    wrong["stops"] = wrong["short"] = goes & empty
    wrong["any stops"] = wrong["any short"] = touched & empty

    # Where a picture itself turns white: from there on all is white, whatever is one with the other, until about where the
    # check looks last; by the cut for half a mm.
    wrong["own changes"] = pictures[0] & (apart(real[:, row(-0.6)], real[:, row(0.6) - 1]) > 0.1)
    wrong["own ends"], wrong["own stops"] = np.zeros(long, bool), np.zeros(long, bool)
    for until in (0.25, 0.15):
        pale = white(real)[:, : row(BLEED - until)]
        turns = np.where(pale.all(1), 0, np.where(pale[:, -1], pale.shape[1] - np.argmin(pale[:, ::-1], 1), 0)) / FINE - INSIDE
        wrong["own ends"] |= (turns > -0.65) & (turns < 0.8)
        wrong["own stops"] |= (turns > 0.3) & (turns < BLEED)
    wrong["own short"] = wrong["own stops"]
    for r in range(row(-0.65), row(0.8)):
        wrong["own ends"] |= ~pale[:, r] & pale[:, r + 1 : r + 1 + FINE // 2].all(1)
    return wrong, far


def stretches(places, gap, least):
    """Stretches of places, those nearer than `gap` mm one, with more than `least` mm in them, from and to in mm."""
    at = np.flatnonzero(places)
    parts = np.split(at, np.flatnonzero(np.diff(at) > gap * FINE) + 1) if len(at) else []
    return [(part[0] / FINE, (part[-1] + 1) / FINE) for part in parts if len(part) / FINE >= least]


def untold(places, low, high, have):
    """How many mm of those places in a stretch nothing that is told covers; whole mm are told."""
    left = places.copy()
    for _, start, end, _ in have:
        left[max(0, int((start - 0.7) * FINE)) : int((end + 0.7) * FINE)] = False
    return left[int(low * FINE) : int(high * FINE)].sum() / FINE


def ends_about(real, own, low, high, far):
    """Whether anything at all ends that far past the cut there: a round is told by how long it is, not by what of it ends."""
    past, most = far or (0, 0)
    part = slice(max(0, int((low - 0.6) * FINE)), int((high + 0.6) * FINE))
    rows = range(max(0, round((past - 0.2 + INSIDE) * FINE)), min(real.shape[1] - 1, round((most + 0.2 + INSIDE) * FINE)))
    return any(
        ((apart(real[part, r], real[part, r + 1]) > 0.02) & (apart(own[part, r], own[part, r + 1]) > 0.02)).any() for r in rows
    )


def as_far(far, low, high):
    """Where along a side something ends that far past the cut."""
    past = (np.arange(far.shape[1]) + 1) / FINE - INSIDE
    return far[:, (past > low) & (past < high)].any(1)


def compared(scene, answer, real, own):
    """What is said of a page against how it is drawn."""
    says, cut = told(answer, scene.bleed)
    wrong = [] if answer["clean"] == (not answer.get("problems")) else ["it says that it is clean, and names problems"]
    if not scene.bleed:
        wrong += [f"a problem: {one}" for one in answer.get("problems", []) if one.startswith(tuple(PROBLEMS))]
        # Half a mm past the cut, from corner to corner.
        past = [real[side][:, round((INSIDE + 0.45) * FINE) : round((INSIDE + 0.55) * FINE) + 1] for side in range(4)]
        most, least = (max(how(~white(one), 1).sum() for one in past) / FINE for how in (np.any, np.all))
        if (
            any(one.startswith(UNNAMED_YET) for one in answer.get("notes", [])) != (least > 1.2)
            and not least <= 1.2 <= most + 0.4
        ):
            wrong.append(f"{least} to {most} mm go past the cut from a side, and it is {'' if least <= 1.2 else 'not '}told")
    elif UNNAMED_YET in str(answer):
        wrong.append("it is told that it has no bleed")
    # Something else half a mm past it, or something thin along it: a hair nearer or farther it is the other. What is thin only
    # where a gradient beside it passes through white ends there with the rest of it.
    also = {"changes": ["line"], "line": ["changes", "ends"], "stops": ["short"]}
    # What an ink with a name comes to in any other way than these two only a press knows: that it can't be told is true of all of it.
    unknown = any(map(has_ink, scene.parts)) and {one["blend"] for one in every(scene.parts)} - {"Normal", "Multiply"}
    for side, (name, bends, pictures) in enumerate(zip(SIDES, bent(scene, INSIDE), pictured(scene, real), strict=True)):
        (surely, sure), (perhaps, maybe) = (judged(real[side], own[side], bends, pictures, one) for one in (True, False))
        # What falls short of the bleed is a problem when 10 mm of it do, all as far out, and there is said to be one.
        for _, low, high, (past, most) in (one for kind in ("stops", "short") for one in says.get(kind, []) if one[0] == side):
            if [side, low, high, (past, most)] in [list(one) for one in says.get("short", [])]:
                much = (perhaps["short"] & as_far(maybe, past - 0.35, most + 0.35)).sum() / FINE
                if much < 9 and not perhaps["own short"].sum() / FINE > 9:
                    wrong.append(f"not a problem: {name} from {low} to {high}, {past} mm past; {much:.1f} mm of it")
            elif scene.bleed and most < BLEED - 0.25 and not cut:
                # What runs aslant and may be seen to end before that counts there, and for a mm on both sides.
                early = np.convolve(as_far(maybe, 0, past - 0.3), np.ones(2 * FINE + 1), "same") > 0
                much = (surely["stops"] & as_far(sure, past - 0.1, past + 0.1) & ~early).sum() / FINE
                if much > 11:
                    wrong.append(f"a problem: {name} from {low} to {high}, {past} mm past; {much:.1f} mm of it")
        for kind in ["ends", "changes", "line", "stops"]:
            ways = [kind, *also.get(kind, []), *(["may change"] if unknown or scene.odd and kind in ("changes", "line") else [])]
            if cut.intersection(ways):
                continue
            have = [one for way in ways for one in says.get(way, []) if one[0] == side]
            # The end of something narrow that one of the check's lines crosses in its middle is an edge aslant to it on both sides.
            for low, high in stretches(surely[kind], 1.5, 2):
                # Where a thing's own end cuts what runs aslant short up to a mm of it is let go, and as much at a page's corner.
                corner = low < 0.1 or high > len(surely[kind]) / FINE - 0.1
                if untold(surely[kind], low, high, have) > (2 if corner else 1.2):
                    wrong.append(f"untold: {kind} {name} from {low:.1f} to {high:.1f}; told {have}")
        for kind, places in says.items():
            for where, low, high, far in places:
                if where != side or kind == "may change" and unknown:
                    continue
                if kind in ("stops", "touches") and ends_about(real[side], own[side], low, high, far):
                    continue
                if kind == "touches":
                    wrong.append(f"not so: touches {name} from {low} to {high}")
                    continue
                start, end = max(0, int((low - 0.6) * FINE)), int((high + 0.6) * FINE)
                there = perhaps[kind][start:end]
                if kind in ("ends", "changes", "stops", "short") and high - low >= 9:
                    there = there | perhaps["own " + kind][start:end]
                if "any " + kind in perhaps and high - low <= 3:
                    there = there | perhaps["any " + kind][start:end]
                at = np.flatnonzero(there) / FINE
                if len(at) / FINE < (0.05 if high - low <= 3 else 0.7):
                    wrong.append(f"not so: {kind} {name} from {low} to {high}")
                elif at[0] > 2.4 or len(there) / FINE - at[-1] > 2.4:
                    wrong.append(
                        f"too long: {kind} {name} from {low} to {high}; it is from {start / FINE + at[0]:.1f} to {start / FINE + at[-1]:.1f}"
                    )
    return wrong


DEEP = 9  # mm looked at inside the cut where a page is one picture


def turns(colours, square):
    """
    Where one even colour turns into another that isn't white, how far past the cut, and where it surely doesn't: with `square` mm
    of each on both sides of what the check looks at, as far as the bleed goes.
    """
    zero, reach = round(DEEP * FINE), 0.6 + 3.2 * square
    inner, outer = colours[:, round((DEEP - reach) * FINE)], colours[:, min(colours.shape[1] - 1, round((DEEP + reach) * FINE))]
    there = colours[:, round((DEEP - reach) * FINE) : min(colours.shape[1], round((DEEP + reach) * FINE))]
    one, other = apart(there, inner[:, None]) < 0.01, apart(there, outer[:, None]) < 0.01
    first, last = np.argmin(one, 1), other.shape[1] - np.argmin(other[:, ::-1], 1)
    past = ((first + last) / 2 - (zero - round((DEEP - reach) * FINE))) / FINE
    sharp = (last - first <= 3) & ~one.all(1) & (apart(inner, outer) > 0.3) & (outer.min(-1) < 0.95)
    near_, far = round((DEEP - 0.5 - square) * FINE), min(colours.shape[1] - 1, round((DEEP + 0.5 + square) * FINE))
    # Alike on both sides, and all that lies between: a strip of something else there is as much a change.
    same = (apart(colours[:, near_ : far + 1], colours[:, near_][:, None]) < 0.1).all(1)
    return sharp & (np.abs(past) < 0.3) & (0.5 + square < BLEED - 0.05), past, same


def compared_flat(answer, real, square):
    """What is said of a page that is one picture, of whose ends only means of squares are known."""
    says, _ = told(answer)
    wrong = []
    for side, name in enumerate(SIDES):
        here, past, same = turns(real[side], square)
        have = [one for one in says.get("changes", []) if one[0] == side]
        for start, end in stretches(here, 0.01, 12 + 2 * square):
            at = past[int(start * FINE) : int(end * FINE)]
            if at.max() - at.min() <= 0.11 and untold(here, start, end, have) > 1.2 + 2 * square:
                wrong.append(f"untold: changes {name} from {start:.1f} to {end:.1f}, {at.mean():.2f} mm past; told {have}")
        for _, low, high, _ in have:
            if same[int(low * FINE) : int(high * FINE)].mean() > 0.4:
                wrong.append(f"not so: changes {name} from {low} to {high}")
        dark = 1 - real[side] @ np.array([0.299, 0.587, 0.114], np.float32)
        many = dark.shape[1]
        inner = int((DEEP - 0.6 - 3 * square) * FINE)
        ground, beyond = dark[:, inner], dark[:, inner:]
        whole = np.abs(beyond - ground[:, None]) < 0.02
        gone = beyond < 0.005
        first = np.where(whole.all(1), many, np.argmin(whole, 1))  # where it is no longer the ground
        after = gone.shape[1] - np.argmin(gone[:, ::-1], 1)  # from where on it is white
        past = (inner + (first + after) / 2) / FINE - DEEP
        sharp = (ground > 0.08) & (after - first <= 3) & gone[:, -1]
        for kind, low, high in (("ends", -0.3, 0.3), ("short", 0.7, BLEED - 0.4)):
            have = [one for one in says.get(kind, []) if one[0] == side]
            here = sharp & (past > low) & (past < high)
            for start, end in stretches(here, 0.01, 12 + 2 * square):
                at = past[int(start * FINE) : int(end * FINE)]
                if at.max() - at.min() <= 0.11 and untold(here, start, end, have) > 1.2 + 2 * square:
                    wrong.append(f"untold: {kind} {name} from {start:.1f} to {end:.1f}, {at.mean():.2f} mm past; told {have}")
        # Loosely: something inside, white at the bleed's edge, and it ends about there, for no more than in which square it
        # does is sure; nor is it along the side, from end to end or but for a square at both.
        ink = dark > 0.02
        ink[:, -3:] = False  # a line hard by the bleed's edge is lost in such squares
        final = np.where(ink.any(1), many - np.argmax(ink[:, ::-1], 1), 0) / FINE - DEEP
        bounds = {"ends": (-0.6, 0.6), "stops": (0.4, BLEED), "short": (0.4, BLEED)}
        for kind, places in says.items():
            for where, low, high, _ in places:
                if where == side and kind != "changes":
                    least, most = bounds.get(kind, (99, -99))
                    at = [
                        final[int(max(0, low + less) * FINE) : int((high - less) * FINE)]
                        for less in (0, min(square, (high - low) / 4))
                    ]
                    if all(((one > least - square) & (one < most + square)).mean() < 0.5 for one in at):
                        wrong.append(f"not so: {kind} {name} from {low} to {high}")
    return wrong


def looked_at(server, kind, seed, number, aloud=False):
    """One page: how many places are named of it, and what is wrong with that by both programs."""
    rnd = random.Random(seed * 1000003 + number)
    scene = Scene(rnd)
    path = WORK / f"{kind}_{seed}_{number if aloud else 'now'}.pdf"
    if kind == "flat":
        made, drawn = Flat(scene, rnd), Pdf(scene).bytes()
        path.write_bytes(made.bytes())
        answer = server.call("check_pdf", path=str(path))
        by = [compared_flat(answer, strips(scene, drawn, DEEP), made.square)]
        if by[0] or aloud:
            by.append(compared_flat(answer, strips(scene, drawn, DEEP, True), made.square))
    else:
        path.write_bytes(Pdf(scene).bytes())
        answer = server.call("check_pdf", path=str(path))
        real = Pdf(scene, judged=True).bytes()
        by = [compared(scene, answer, strips(scene, real, INSIDE), own_strips(scene))]
        if by[0] or aloud:
            by.append(compared(scene, answer, strips(scene, real, INSIDE, True), own_strips(scene, True)))
    if aloud:
        print(path, json.dumps(answer, indent=1), *by, sep="\n")
    kinds = [{one.split(" from ")[0] for one in wrong} for wrong in by]
    places = sum(map(len, told(answer, kind == "flat" or scene.bleed)[0].values()))
    return places, [one for one in by[0] if all(one.split(" from ")[0] in kind for kind in kinds)]


def main():
    began = time.time()
    WORK.mkdir(exist_ok=True)
    if len(sys.argv) > 4:
        with Server() as server:
            looked_at(server, sys.argv[1], int(sys.argv[2]), int(sys.argv[4]), aloud=True)
    elif len(sys.argv) > 1:
        kind, seed, count = sys.argv[1], int(sys.argv[2]), int(sys.argv[3])
        wrong, places = [], 0
        with Server() as server:
            for number in range(count):
                named, by = looked_at(server, kind, seed, number)
                places += named
                wrong += [f"{kind} {seed} {number}: {one}" for one in by]
            print(json.dumps({"pages": count, "places": places, "wrong": wrong, "version": server.version}))
    else:
        parts = side_by_side(PARTS, at_once=12)
        drawn, flat = (
            [part for part, (kind, *_) in zip(parts, PARTS, strict=True) if kind == which] for which in ("drawn", "flat")
        )
        receipt(
            "edges",
            [one for part in parts for one in part["wrong"]],
            began,
            what="what check_pdf says of the cut line of random pages, against how MuPDF and PDFium draw them",
            version=parts[0]["version"],
            against={"mupdf": pymupdf.mupdf_version, "pdfium": str(pdfium.version.PDFIUM_INFO)},
            pages=sum(part["pages"] for part in drawn),
            pages_as_one_picture=sum(part["pages"] for part in flat),
            places_told=sum(part["places"] for part in parts),
        )


main()
