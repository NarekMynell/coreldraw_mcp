# /// script
# requires-python = ">=3.12"
# dependencies = ["numpy", "shapely"]
# ///
"""
What check_dxf says of random plates, against the same plates worked out by shapely: their size, pieces, holes and metres of
cut, and where the steel, a hole or a gap is narrower than the plate is thick.

    uv run checks/contours.py               the plates the receipt counts
    uv run checks/contours.py 7 100         a hundred others, by a seed

A place is thin where a disc of the plate's thickness doesn't reach. What is told has to be so, and the narrowest place of
each kind that shapely finds has to be told, with its width; so has what touches, and nothing else.
"""

import json
import math
import random
import re
import sys
import time

import numpy as np
import shapely
from common import WORK, Server, receipt, side_by_side
from shapely import LineString, Point, Polygon, box, maximum_inscribed_circle, unary_union
from shapely.ops import linemerge, nearest_points

PARTS = [(seed, 300) for seed in range(1, 9)]
HAIR = 0.05  # mm of the thickness that are let go: a hole as wide as the plate is thick is fine
TOUCH = 0.02  # mm: contours nearer than this touch
JAG = 2  # mm round, on one contour: where it comes near itself round no more than this is the cut's roughness


def turned(points, angle, x, y, over):
    c, s = math.cos(angle), math.sin(angle)
    points = [(-a, b) if over else (a, b) for a, b in points]
    return [(a * c - b * s + x, a * s + b * c + y) for a, b in points]


def circle(x, y, radius):
    many = max(8, math.ceil(math.pi / math.acos(1 - 0.01 / radius)))
    return [(x + radius * math.cos(math.tau * i / many), y + radius * math.sin(math.tau * i / many)) for i in range(many)]


def slot(long, radius):
    bend = [(radius * math.sin(math.pi * i / 24), radius * math.cos(math.pi * i / 24)) for i in range(25)]
    return [(long + a, -b) for a, b in bend] + [(-long - a, b) for a, b in bend]


class Plates:
    """Random plates with all kinds of teeth, notches and holes; the first contour is the outline."""

    def __init__(self, seed):
        self.rnd = random.Random(seed)

    def notched(self, w, h):
        rnd, sides = self.rnd, []
        for y, into in ((0, 1), (h, -1)):
            side, x = [], rnd.uniform(3, 10)
            while x < w - 12:
                wide, deep = rnd.uniform(1, 12), rnd.uniform(1, h * 0.8)
                kind = rnd.choice(["square", "sharp", "round", "slanted"])
                if kind == "square":
                    notch = [(0, 0), (0, deep), (wide, deep), (wide, 0)]
                elif kind == "sharp":
                    notch = [(0, 0), (wide / 2, deep), (wide, 0)]
                elif kind == "round":
                    r = wide / 2
                    deep = max(deep, r) - r
                    bend = [(r - r * math.cos(math.pi * i / 20), deep + r * math.sin(math.pi * i / 20)) for i in range(21)]
                    notch = [(0, 0), *bend, (wide, 0)]
                else:
                    notch = [(0, 0), (rnd.uniform(0, 4), deep), (wide + rnd.uniform(0, 4), deep), (wide + 4, 0)]
                side += [(x + a, y + into * b) for a, b in notch]
                x += wide + 4 + rnd.uniform(1, 25)
            sides.append(side)
        return [(0, 0), *sides[0], (w, 0), (w, h), *reversed(sides[1]), (0, h)]

    def comb(self, teeth):
        rnd, points, x = self.rnd, [(0, 0)], 0
        for _ in range(teeth):
            between, wide, long = rnd.uniform(2, 14), rnd.uniform(1, 12), rnd.uniform(3, 60)
            points += [(x + between, 0), (x + between, -long), (x + between + wide, -long), (x + between + wide, 0)]
            x += between + wide
        return [*points, (x + 5, 0), (x + 5, 20), (0, 20)]

    def star(self, points, low, high):
        reach = [self.rnd.uniform(low, high) for _ in range(points)]
        return [(r * math.cos(math.tau * i / points), r * math.sin(math.tau * i / points)) for i, r in enumerate(reach)]

    def wave(self):
        rnd = self.rnd
        long, wide, high, each = rnd.uniform(60, 200), rnd.uniform(8, 30), rnd.uniform(0, 6), rnd.uniform(15, 80)
        along = [long * i / 200 for i in range(201)]
        under = [(x, high * math.sin(math.tau * x / each * 1.3)) for x in along]
        return under + [(x, wide + high * math.sin(math.tau * x / each + 1)) for x in reversed(along)]

    def gear(self):
        rnd = self.rnd
        teeth, radius, deep, tip = rnd.randint(5, 60), rnd.uniform(8, 80), rnd.uniform(1, 15), rnd.choice([0, 0, 0.1, 0.4])
        points = []
        for i in range(teeth):
            for part, reach in ((0, radius), (0.5 - tip / 2, radius + deep), (0.5 + tip / 2, radius + deep)):
                angle = math.tau * (i + part) / teeth
                points.append((reach * math.cos(angle), reach * math.sin(angle)))
        return points

    def saw(self):
        rnd = self.rnd
        long, wide, deep, each = rnd.uniform(40, 200), rnd.uniform(6, 40), rnd.uniform(1, 8), rnd.uniform(2, 12)
        many = 2 * max(3, int(long / each))
        under = [(i * each / 2, -deep if i % 2 else 0) for i in range(many + 1)]
        return under + [(i * each / 2, wide + (deep if i % 2 else 0)) for i in range(many, -1, -1)]

    def outline(self):
        rnd = self.rnd
        kind = rnd.choice(["plain", "plain", "notched", "notched", "comb", "star", "wave", "gear", "saw"])
        w, h = rnd.uniform(50, 250), rnd.uniform(20, 120)
        if kind == "plain":
            return [(0, 0), (w, 0), (w, h), (0, h)]
        if kind == "star":
            return self.star(rnd.randint(5, 30), rnd.uniform(5, 40), rnd.uniform(41, 90))
        made = {"notched": lambda: self.notched(w, h), "comb": lambda: self.comb(rnd.randint(2, 9))}
        return made.get(kind, getattr(self, kind))()

    def hole(self):
        rnd = self.rnd
        kind = rnd.choice(["round", "square", "slot", "star", "notched", "comb"])
        size = 1
        if kind == "round":
            points = circle(0, 0, rnd.uniform(0.5, 12))
        elif kind == "square":
            a, b = rnd.uniform(1, 20), rnd.uniform(1, 20)
            points = [(-a, -b), (a, -b), (a, b), (-a, b)]
        elif kind == "slot":
            points = slot(rnd.uniform(1, 25), rnd.uniform(0.6, 8))
        elif kind == "star":
            points, size = self.star(rnd.randint(5, 20), 15, 60), 0.2
        else:
            size = rnd.uniform(0.15, 0.5)
            points = self.comb(rnd.randint(2, 5)) if kind == "comb" else self.notched(rnd.uniform(60, 150), rnd.uniform(15, 60))
        return turned([(a * size, b * size) for a, b in points], rnd.uniform(0, math.tau), 0, 0, False)

    def moved(self, hole, others):
        """A hole moved to a hair from what is nearest to it."""
        near = [nearest_points(LineString([*hole, hole[0]]), LineString([*one, one[0]])) for one in others]
        here, there = min(near, key=lambda pair: pair[0].distance(pair[1]))
        part = 1 - self.rnd.uniform(0.003, 0.05) / here.distance(there)
        return turned(hole, 0, (there.x - here.x) * part, (there.y - here.y) * part, False)

    def next(self):
        rnd = self.rnd
        while True:
            outline = self.outline()
            plate = Polygon(outline)
            if not plate.is_valid:
                continue
            holes, (x0, y0, x1, y1) = [], plate.bounds
            for _ in range(rnd.randint(0, 10)):
                hole = turned(self.hole(), 0, rnd.uniform(x0, x1), rnd.uniform(y0, y1), False)
                made = Polygon(hole)
                apart = all(made.distance(Polygon(one)) > 0.15 for one in holes)
                if made.is_valid and apart and plate.contains(made.buffer(0.15)):
                    holes.append(hole)
            if holes and rnd.random() < 0.2:
                holes.append(self.moved(holes.pop(), [outline, *holes]))
            angle = rnd.choice([0, 0, math.pi / 2, rnd.uniform(0, math.tau)])
            place = angle, rnd.uniform(-300, 300), rnd.uniform(-300, 300), rnd.random() < 0.5
            contours = [turned(one, *place) for one in [outline, *holes]]
            # As a file has them: numbers with six places.
            contours = [[(round(x, 6), round(y, 6)) for x, y in one] for one in contours]
            if Polygon(contours[0], contours[1:]).is_valid:
                return contours, rnd.choice([1, 2, 3, 5, 8, 10, 15])


def dxf(contours):
    words = ["0", "SECTION", "2", "HEADER", "9", "$ACADVER", "1", "AC1015", "9", "$INSUNITS", "70", "4", "0", "ENDSEC"]
    words += ["0", "SECTION", "2", "ENTITIES"]
    for points in contours:
        words += ["0", "LWPOLYLINE", "8", "cut", "90", str(len(points)), "70", "1"]
        for x, y in points:
            words += ["10", f"{x:.6f}", "20", f"{y:.6f}"]
    return "\n".join([*words, "0", "ENDSEC", "0", "EOF", ""])


def told(answer):
    """Of each kind how thin the first of its places is, and where up to five of them are."""
    said = {}
    for one in answer.get("tooThin", []):
        kind = "steel" if one.startswith("steel") else "gap" if re.match(r"\d+ gap", one) else "hole"
        narrowest, places = float(re.search(r"from ([\d.]+) mm: at", one)[1]), one.split(" mm: at ")[1]
        said[kind] = narrowest, [Point(float(x), float(y)) for x, y in re.findall(r"\((-?[\d.]+), (-?[\d.]+)\)", places)]
    return said


def touching(rings):
    """Whether contours come so near one another, or one itself, that a table can't tell them apart: yes, no, or None."""
    apart = min((one.distance(other) for i, one in enumerate(rings) for other in rings[:i]), default=1)
    unsure = abs(apart - TOUCH) < 0.001
    for ring in rings:
        spots = shapely.get_coordinates(ring)
        spots = spots[np.append(True, np.diff(spots, axis=0).any(1))]  # a corner may be there twice
        sides = shapely.linestrings(np.stack([spots[:-1], spots[1:]], 1))
        ends = np.cumsum(shapely.length(sides))
        one, other = shapely.STRtree(sides).query(sides, predicate="dwithin", distance=TOUCH + 0.001)
        beside = (other - one) % len(sides)
        apart_on_it = (one < other) & (beside > 1) & (beside < len(sides) - 1)  # neighbours meet at their corner
        one, other = one[apart_on_it], other[apart_on_it]
        between = np.append(0, ends)[other] - ends[one]
        way = np.minimum(between, ring.length - between - shapely.length(sides[one]) - shapely.length(sides[other]))
        near = shapely.distance(sides[one], sides[other])
        if (near[way > JAG] < TOUCH - 0.001).any():
            return True
        unsure |= len(near) > 0
    return None if unsure else apart < TOUCH


def necks(shape, rings, thickness):
    """The places of a shape that a disc a little smaller than the plate is thick doesn't reach, with their widths."""
    radius = 0.9 * (thickness - HAIR) / 2
    left = shape.difference(shape.buffer(-radius, quad_segs=32).buffer(radius + 0.01, quad_segs=32))
    for part in getattr(left, "geoms", [left]):
        if part.geom_type != "Polygon" or part.area < 0.02 * thickness**2:
            continue
        sides = []
        for ring in rings:
            along = ring.intersection(part.buffer(0.004))
            along = linemerge(along) if along.geom_type == "MultiLineString" else along
            sides += [one for one in getattr(along, "geoms", [along]) if one.geom_type == "LineString" and one.length > 0.3]
        wide = min((one.distance(other) for i, one in enumerate(sides) for other in sides[:i]), default=math.inf)
        if 0.05 <= wide <= 0.85 * thickness:  # corners, where two sides meet, are no thin places
            yield wide, part.representative_point()


def widths(kind, place, rings):
    """How wide it may be at a place that is told, from and to, in each way it may be meant."""
    away = sorted(ring.distance(place) for ring in rings)
    if away[0] < 0.1:  # between two contours: it is told at the edge of one of them
        yield from ((one, one) for one in away[1:])
        if min(away[1:], default=1) < 0.1:  # where two touch, which is told by itself, it may be how far the next side is
            yield 0, math.inf
    for number, ring in enumerate(rings):
        whole, near = Polygon(ring), ring.distance(place)
        inside = whole.contains(place)
        if near > 8 or near > 0.1 and kind != (("steel", "gap"), ("hole", "steel"))[number > 0][not inside]:
            continue
        # In the middle between two sides of one, which are no corner: the way round is about twice as long as the way across.
        sides = ring.intersection(place.buffer(near + 0.2))
        feet = [ring.project(nearest_points(side, place)[0]) for side in getattr(sides, "geoms", [sides])]
        ways = [abs(one - other) for one in feet for other in feet]
        if max(min(way, ring.length - way) for way in ways) > max(3.3 * near, 1.9):
            yield 2 * near, 2 * near
        if inside:  # all of it
            disc = 2 * maximum_inscribed_circle(whole, tolerance=0.01).length
            corners = shapely.get_coordinates(whole.minimum_rotated_rectangle)
            yield disc, max(disc, min(math.dist(corners[0], corners[1]), math.dist(corners[1], corners[2])))


def compared(answer, contours, thickness):
    """What is said of a plate against what shapely makes of it."""
    wrong = []
    plate, holes = Polygon(contours[0], contours[1:]), [Polygon(one) for one in contours[1:]]
    rings = [LineString([*one, one[0]]) for one in contours]
    x0, y0, x1, y1 = plate.bounds
    real = {"widthMm": x1 - x0, "heightMm": y1 - y0, "pieces": 1, "holes": len(holes), "cutMetres": plate.length / 1000}
    for key, value in real.items():
        if abs(answer.get(key, 0) - value) > 0.0051:
            wrong.append(f"{key} {answer.get(key, 0)}, really {value:.3f}")
    touch, problems = touching(rings), answer.get("problems", [])
    if touch is not None and touch != bool(problems):
        wrong.append(f"told: {problems}, really {'something' if touch else 'nothing'} touches")

    says = told(answer)
    around = box(x0 - 50, y0 - 50, x1 + 50, y1 + 50).difference(Polygon(contours[0]))
    shapes = {"steel": (plate, rings), "hole": (unary_union(holes), rings[1:]), "gap": (around, rings[:1])}
    found = 0
    for kind, (shape, sides) in shapes.items():
        narrowest, places = says.get(kind, (math.inf, []))
        for number, place in enumerate(places):  # told with one digit after the point
            ways = list(widths(kind, place, rings))
            if all(low > thickness + 0.15 for low, _ in ways):
                wrong.append(f"no thin {kind} at {place.x}, {place.y}: {ways}")
            elif number == 0 and not any(low - 0.25 < narrowest < high + 0.25 for low, high in ways):
                wrong.append(f"{kind} at {place.x}, {place.y} isn't {narrowest} mm wide: {ways}")
        thin = [neck for one in getattr(shape, "geoms", [shape]) for neck in necks(one, sides, thickness)]
        found += len(thin)
        wide, place = min(thin, key=lambda neck: neck[0], default=(math.inf, None))
        if thin and narrowest > wide + 0.11:
            wrong.append(f"untold: {kind} of {wide:.2f} mm at {place.x:.1f}, {place.y:.1f}; told {says.get(kind, 'nothing')}")
    return wrong, sum(len(places) for _, places in says.values()), found, bool(touch)


def main():
    began = time.time()
    WORK.mkdir(exist_ok=True)
    if len(sys.argv) == 1:
        parts = side_by_side(PARTS)
        receipt(
            "contours",
            [one for part in parts for one in part["wrong"]],
            began,
            what="what check_dxf says of random plates, against what shapely makes of the same",
            version=parts[0]["version"],
            against={"shapely": shapely.__version__},
            **{key: sum(part[key] for part in parts) for key in ("plates", "touching", "thin_told", "thin_found")},
        )
    seed, count = int(sys.argv[1]), int(sys.argv[2])
    plates, wrong, sums = Plates(seed), [], [0, 0, 0]
    path = WORK / f"plate_{seed}.dxf"
    with Server() as server:
        for number in range(count):
            contours, thickness = plates.next()
            path.write_text(dxf(contours), encoding="ascii")
            by, *here = compared(server.call("check_dxf", path=str(path), thickness=thickness), contours, thickness)
            sums = [one + other for one, other in zip(sums, here, strict=True)]
            if by:
                (WORK / f"plate_{seed}_{number}.dxf").write_text(dxf(contours), encoding="ascii")
            wrong += [f"{seed} {number}, {thickness} mm: {one}" for one in by]
        counted = dict(zip(("thin_told", "thin_found", "touching"), sums, strict=True))
        print(json.dumps({"plates": count, **counted, "wrong": wrong, "version": server.version}))


main()
