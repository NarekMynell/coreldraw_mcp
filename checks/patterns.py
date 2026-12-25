# /// script
# requires-python = ">=3.12"
# dependencies = ["numpy", "pillow", "pymupdf"]
# ///
"""
What check_pdf says of random pages full of a pattern, of which it is known from how they are made what is wrong with them:
one that goes on through the whole bleed is good, wherever its things happen to end; one cut off at the cut line isn't, nor is
one that is cut off within the bleed.

    uv run checks/patterns.py                   the pages the receipt counts
    uv run checks/patterns.py bricks 7 30       thirty others of one kind, by a seed
    uv run checks/patterns.py bricks 7 30 12    the 12th of them alone, with all that is said of it
"""

import json
import math
import random
import re
import sys
import time

import numpy as np
import pymupdf
from common import WORK, Server, pdf, receipt, side_by_side
from pages import BLEED, PT, ellipse, path, polygon, said

EACH, SEEDS = 40, 2
FINE = 20  # dots a mm, as what is cut off is looked at
SIDES = ["left", "right", "bottom", "top"]
WHITE, GROUNDS = "0 0 0 0", ["0.05 0 0.15 0", "0 0 0 0.15", "0.9 0.6 0 0.3", "0 0.3 0.9 0"]
INKS = ["0 0.8 0.9 0", "0.7 0.1 0 0", "0.6 0 0.9 0.2", "0.2 0.8 0 0", "0 0 0 1", "1 0.5 0 0"]

pymupdf.TOOLS.set_aa_level(0)
pymupdf.TOOLS.set_icc(False)


class Page:
    """A page of so many mm, with a ground or none, and room for a pattern that goes on past the bleed."""

    def __init__(self, rnd):
        self.rnd = rnd
        self.w, self.h = round(rnd.uniform(50, 120), rnd.choice([0, 1])), round(rnd.uniform(40, 120), rnd.choice([0, 1]))
        self.ground = rnd.choice([WHITE, *rnd.sample(GROUNDS, 2)])
        self.inks = rnd.sample([one for one in INKS if one != self.ground], 3)
        self.alone = rnd.random() < 0.5  # each thing painted by itself, or all of one ink at once

    def rows(self, step, long, low=-12.0):
        """Places that far apart, from before the page to after it."""
        at = low - self.rnd.uniform(0, step)
        while at < long + 12:
            yield at
            at += step

    def spread(self, count, colours=3):
        """So many outlines anywhere on 100 cm2 of the page, in the inks by turns."""
        many = round(count * (self.w + 12) * (self.h + 12) / 10000) + 4
        return [(self.rnd.uniform(-6, self.w + 6), self.rnd.uniform(-6, self.h + 6), i % colours) for i in range(many)]


def turned(points, x, y, angle):
    c, s = math.cos(angle), math.sin(angle)
    return [(x + a * c - b * s, y + a * s + b * c) for a, b in points]


def box(x, y, wide, high):
    return polygon([(x, y), (x + wide, y), (x + wide, y + high), (x, y + high)])


# Each gives its things: (which ink, contours), or (which ink, contours, the width of the line they are).


def confetti(page):
    return [(ink, ellipse(x, y, r, r, False)) for x, y, ink in page.spread(200) for r in [page.rnd.uniform(1, 4)]]


def polka(page):
    step = page.rnd.choice([4, 5, 6, 8, 10])
    r = step * page.rnd.uniform(0.2, 0.42)
    for row, y in enumerate(page.rows(step, page.h)):
        for x in page.rows(step, page.w):
            yield 0, ellipse(x + row % 2 * step / 2, y, r, r, False)


def leaves(page):
    for x, y, ink in page.spread(220):
        long, bow = page.rnd.uniform(4, 12), page.rnd.uniform(0.1, 0.35)
        there = turned([(0, 0), (0.3, bow), (0.7, bow), (1, 0), (0.7, -bow), (0.3, -bow), (0, 0)], 0, 0, 0)
        there = turned([(a * long, b * long) for a, b in there], x, y, page.rnd.uniform(0, 7))
        yield ink, [("m", there[:1]), ("c", there[1:4]), ("c", there[4:]), ("h", [])]


def scales(page):
    r = page.rnd.uniform(2, 6)
    rows = list(page.rows(r, page.h))
    for row, y in reversed(list(enumerate(rows))):
        for x in page.rows(2 * r, page.w):
            for ink, part in ((0, 1), (1, 0.7), (2, 0.4)):
                yield ink, ellipse(x + row % 2 * r, y, r * part, r * part, False)


def waves(page):
    rnd = page.rnd
    deep, long, step, phase = rnd.uniform(1, 5), rnd.uniform(12, 40), rnd.uniform(4, 10), rnd.uniform(0, 7)
    fine, along = rnd.choice([0.25, 0.5, 0.8]), rnd.random() < 0.5
    here, there = (page.w, page.h) if along else (page.h, page.w)
    places = [-10 + fine * i for i in range(round((here + 20) / fine))]
    for i, y in enumerate(page.rows(step, there, -20)):
        line = [(x, y + deep * math.sin(2 * math.pi * x / long + phase)) for x in places]
        both = line + [(x, up + step * 0.5) for x, up in reversed(line)]
        yield i % 2, polygon(both if along else [(up, x) for x, up in both])


def bricks(page):
    rnd = page.rnd
    wide, high, joint, bond = rnd.uniform(6, 25), rnd.uniform(3, 8), rnd.uniform(0.3, 1.2), rnd.choice([2, 2, 3, 4])
    across, upright = rnd.uniform(0, wide), rnd.random() < 0.3
    here, there = (page.h, page.w) if upright else (page.w, page.h)
    for row, y in enumerate(page.rows(high, there)):
        x = -2 * wide - 6 + across + row % bond * wide / bond
        while x < here + 6:
            yield 0, box(y, x, high - joint, wide - joint) if upright else box(x, y, wide - joint, high - joint)
            x += wide


def tiles(page):
    """Squares of several inks side by side, or a chessboard."""
    size, chess = page.rnd.uniform(3, 12), page.rnd.random() < 0.5
    across = list(page.rows(size, page.w))
    for row, y in enumerate(page.rows(size, page.h)):
        for i, x in enumerate(across):
            if chess and (row + i) % 2:
                continue
            yield 0 if chess else page.rnd.randrange(3), box(x, y, size, size)


def stripes(page):
    rnd = page.rnd
    step = rnd.uniform(1.5, 12)
    angle = rnd.choice([0, math.pi / 2, math.pi / 4, rnd.uniform(0, math.pi), rnd.uniform(-0.05, 0.05)])
    wide, x, y = step * rnd.uniform(0.2, 0.8), page.w / 2, page.h / 2
    for at in page.rows(step, 220, -220):
        yield 0, polygon(turned([(-220, at), (220, at), (220, at + wide), (-220, at + wide)], x, y, angle))


def lines(page):
    """Thin lines one beside the other, or both ways, as ruled paper has them."""
    rnd = page.rnd
    step, width, both = rnd.uniform(1, 6), rnd.choice([0.1, 0.2, 0.3, 0.5]), rnd.random() < 0.5
    upright = both or rnd.random() < 0.5
    if upright:
        for x in page.rows(step, page.w):
            yield 0, [("m", [(x, -10)]), ("l", [(x, page.h + 10)])], width
    if both or not upright:
        for y in page.rows(step, page.h):
            yield 0, [("m", [(-10, y)]), ("l", [(page.w + 10, y)])], width


def plaid(page):
    rnd = page.rnd
    for upright in (True, False):
        step = rnd.uniform(4, min(page.w, page.h) / 5)
        for ink, at, wide in ((0, 0, step * 0.4), (1, step * 0.55, step * 0.15)):
            begins = -30 - rnd.uniform(0, step) + at
            while begins < (page.w if upright else page.h) + 6:
                yield ink, box(begins, -10, wide, page.h + 20) if upright else box(-10, begins, page.w + 20, wide)
                begins += step


def zigzags(page):
    rnd = page.rnd
    wide, high, step = rnd.uniform(4, 14), rnd.uniform(1.5, 8), rnd.uniform(4, 10)
    first = -14 - rnd.uniform(0, wide)
    corners = [(first + i * wide / 2, high * (i % 2)) for i in range(round((page.w + 40) / wide * 2))]
    for i, y in enumerate(page.rows(step, page.h, -20)):
        yield i % 2, polygon([(x, y + up) for x, up in corners] + [(x, y + up + step / 2) for x, up in reversed(corners)])


def honeycomb(page):
    r = page.rnd.uniform(2, 7)
    wide, part, lying = r * math.sqrt(3), page.rnd.uniform(0.75, 0.97), page.rnd.random() < 0.5
    here, there = (page.h, page.w) if lying else (page.w, page.h)
    for row, y in enumerate(page.rows(1.5 * r, there, -16)):
        x = -16 + row % 2 * wide / 2
        while x < here + 12:
            corners = [(x + part * r * math.sin(i * math.pi / 3), y + part * r * math.cos(i * math.pi / 3)) for i in range(6)]
            yield row % 3, polygon([(b, a) for a, b in corners] if lying else corners)
            x += wide


def triangles(page):
    wide = page.rnd.uniform(4, 14)
    high = wide * page.rnd.uniform(0.6, 1.2)
    for row, y in enumerate(page.rows(high, page.h, -16)):
        x = -30 + row % 2 * wide / 2
        while x < page.w + 16:
            yield row % 3, polygon([(x, y), (x + wide, y), (x + wide / 2, y + high)])
            x += wide


PATTERNS = {
    one.__name__: one
    for one in (confetti, polka, leaves, scales, waves, bricks, tiles, stripes, lines, plaid, zigzags, honeycomb, triangles)
}


def own_ends(page, things):
    """How far past each of the four cut lines the things with straight edges begin and end themselves."""
    ends = [[] for _ in SIDES]
    for _, contours, *width in things:
        if any(word == "c" for word, _ in contours):
            continue
        points = [one for _, spots in contours for one in spots]
        half = width[0] / 2 if width else 0
        for way, (spots, long) in enumerate(zip(zip(*points, strict=True), (page.w, page.h), strict=True)):
            for one in (min(spots) - half, max(spots) + half):
                ends[2 * way].append(-one)
                ends[2 * way + 1].append(one - long)
    return [np.array(one or [99.0]) for one in ends]


def drawn(page, things, frame=None):
    """The words that paint it all, in mm from the cut's corner; within a frame if there is one."""
    whole = path(box(-BLEED, -BLEED, page.w + 2 * BLEED, page.h + 2 * BLEED))
    words = [f"{page.ground} k {whole} f"] if page.ground != WHITE else []
    if frame:
        left, right, low, high = frame
        words.append("q " + path(box(-left, -low, page.w + left + right, page.h + low + high)) + " W n")
    together = {}
    for i, (ink, contours, *width) in enumerate(things):
        together.setdefault((i if page.alone else 0, ink, *width), []).append(path(contours))
    for (_, ink, *width), paths in together.items():
        words.append(" ".join([page.inks[ink], f"K {said(*width)} w" if width else "k", *paths, "S" if width else "f"]))
    return " ".join(words + ["Q"] if frame else words)


def made(page, words):
    wide, high = (page.w + 2 * BLEED) * PT, (page.h + 2 * BLEED) * PT
    words = f"{said(PT, 0, 0, PT, BLEED * PT, BLEED * PT)} cm {words}".encode()
    cut = said(BLEED * PT, BLEED * PT, wide - BLEED * PT, high - BLEED * PT)
    boxes = f"/MediaBox [0 0 {said(wide, high)}] /TrimBox [{cut}] /BleedBox [0 0 {said(wide, high)}]"
    return pdf(
        [
            b"<< /Type /Catalog /Pages 2 0 R >>",
            b"<< /Type /Pages /Count 1 /Kids [3 0 R] >>",
            f"<< /Type /Page /Parent 2 0 R {boxes} /Contents 4 0 R /Resources << >> >>".encode(),
            b"<< /Length %d >>\nstream\n%s\nendstream" % (len(words), words),
        ]
    )


def cut_off(page, data, frame):
    """
    Along each side, whether something of the pattern is cut off there: it isn't the ground just inside the frame, nor from
    there to the cut line.
    """
    with pymupdf.open("pdf", data) as opened:
        shown = opened[0].get_pixmap(matrix=pymupdf.Matrix(FINE / PT, FINE / PT), colorspace=pymupdf.csRGB, alpha=False)
    dots = np.frombuffer(shown.samples, np.uint8).reshape(shown.height, shown.width, 3)[::-1].astype(int)
    seen, edge = np.abs(dots - dots[2, 2]).sum(-1) > 60, round(BLEED * FINE)
    seen = [part[edge:-edge] for part in (seen, seen[:, ::-1], seen.T, seen.T[:, ::-1])]  # each side with the bleed's edge first
    return [
        side[:, round((BLEED - one + 0.12) * FINE) : round((BLEED - min(one - 0.4, 0.45)) * FINE) + 1].all(1)
        for side, one in zip(seen, frame, strict=True)
    ]


SAYS = {
    "what reaches the cut line": "at",
    "past the cut line lies": "at",
    "something thin lies": "at",
    "what goes past the cut line ends": "short",
}


def told(problems):
    """What is called wrong: (at the cut or short of the bleed, side, from, to), and what of it isn't named place by place."""
    places, more = [], set()
    for one in problems:
        kind = next((kind for begins, kind in SAYS.items() if one.startswith(begins)), None)
        if kind is None:
            places.append((one, -1, 0, 0))
        for side, low, high in re.findall(r"(left|right|bottom|top) from (-?\d+) to (-?\d+) mm", one):
            places.append((kind, SIDES.index(side), int(low), int(high)))
        if re.search(r" and \d+ more", one):
            more.add(kind)
    return places, more


def looked_at(server, name, seed, number, aloud=False):
    """One pattern three times: whole, cut off about the cut line, and cut off in the bleed."""
    rnd = random.Random(f"{name} {seed} {number}")
    while True:
        page = Page(rnd)
        things = list(PATTERNS[name](page))
        ends = own_ends(page, things)
        if all(np.abs(one).min() > 0.07 for one in ends):  # nearer to a cut line nobody would let it lie
            break

    def about(low, high):
        """A frame somewhere between, on each side where hardly anything ends by itself."""
        tries = [[rnd.uniform(low, high) for _ in range(30)] for _ in SIDES]
        return [max(some, key=lambda at, own=own: np.abs(own - at).min()) for some, own in zip(tries, ends, strict=True)]

    wrong = []

    def asked(what, words):
        file = WORK / f"{name}_{seed}_{f'{number}_{what}' if aloud else 'now'}.pdf"
        data = made(page, words)
        file.write_bytes(data)
        answer = server.call("check_pdf", path=str(file), size=f"{page.w}x{page.h}", bleed=BLEED, colors="cmyk")
        if aloud:
            print(file, json.dumps(answer, indent=1))
        return data, answer

    _, answer = asked("whole", drawn(page, things))
    # A thin line along the cut is one, whatever it is a part of.
    thin = own_ends(page, [one for one in things if len(one) > 2 and one[2] < 0.55])
    if any(side < 0 or np.abs(thin[side]).min() > 0.6 for _, side, *_ in told(answer.get("problems", []))[0]):
        wrong.append(f"called bad: {answer.get('problems', answer)}")

    for what, frame in (
        ("at", [rnd.choice([0, 0, 0, one]) for one in about(-0.35, 0.35)]),
        ("short", about(0.6, BLEED - 0.4)),
    ):
        # In the bleed it is what paper follows that ends.
        if what == "short" and page.ground != WHITE:
            continue
        data, answer = asked(what, drawn(page, things, frame))
        places, more = told(answer.get("problems", []))
        for side, there in enumerate(cut_off(page, data, frame)):
            have = [one for one in places if one[1] == side]
            if any(kind not in ("at", what) for kind, *_ in have):
                wrong.append(f"{what} {frame[side]:.2f}: {SIDES[side]} is told as {have}")
            # Where a thing ends by itself about there, nobody sees which of both it is.
            if np.abs(ends[side] - frame[side]).min() < 0.6:
                continue
            left = there.copy()
            for _, _, low, high in have:
                left[int(max(0, low - 0.8) * FINE) : int((high + 0.8) * FINE)] = False
            # A place is told from a mm on, what falls short of the bleed from 10 mm in all on; where a bend passes it isn't.
            enough = there.sum() / FINE >= (3 if what == "at" else 16)
            runs = np.diff(np.flatnonzero(np.diff(np.concatenate(([0], left.astype(int), [0])))))[::2] / FINE
            if enough and not more and any(run > (2.5 if what == "at" else 5) for run in runs):
                wrong.append(f"{what} {frame[side]:.2f}: {SIDES[side]} is told only as {have}, with {max(runs):.1f} mm left out")
    return wrong


def main():
    began = time.time()
    WORK.mkdir(exist_ok=True)
    if len(sys.argv) > 4:
        with Server() as server:
            print(*looked_at(server, sys.argv[1], int(sys.argv[2]), int(sys.argv[4]), aloud=True), sep="\n")
    elif len(sys.argv) > 1:
        name, seed, count = sys.argv[1], int(sys.argv[2]), int(sys.argv[3])
        with Server() as server:
            wrong = [f"{name} {seed} {number}: {one}" for number in range(count) for one in looked_at(server, name, seed, number)]
            print(json.dumps({"wrong": wrong, "version": server.version}))
    else:
        parts = side_by_side([(name, seed, EACH) for seed in range(1, SEEDS + 1) for name in PATTERNS], at_once=12)
        receipt(
            "patterns",
            [one for part in parts for one in part["wrong"]],
            began,
            what="what check_pdf says of random pages full of a pattern: whole, cut off at the cut line, cut off in the bleed",
            version=parts[0]["version"],
            patterns=len(PATTERNS),
            pages=len(PATTERNS) * EACH * SEEDS,
        )


main()
