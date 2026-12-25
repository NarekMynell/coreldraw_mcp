# /// script
# requires-python = ">=3.12"
# dependencies = ["ezdxf==1.4.5", "numpy", "scipy"]
# ///
"""
What check_dxf measures of random drawings, against what ezdxf, which wrote them, and scipy make of the same files: how
large each thing in them is and how long its lines are.

    uv run checks/drawings.py               the drawings the receipt counts
    uv run checks/drawings.py 7 100         a hundred others, by a seed

Everything a table can follow is in them: lines, arcs, circles, ellipses, polylines with bends, splines of every kind, blocks
in blocks, turned, mirrored, stretched and laid down in rows; in every unit, in files of every version from R12 on.
"""

import json
import math
import random
import re
import sys
import time
from itertools import pairwise

import ezdxf
import numpy as np
import scipy
from common import WORK, Server, receipt, side_by_side
from ezdxf.math import Vec3, fit_points_to_cad_cv

PARTS = [(seed, 40) for seed in range(1, 9)]
UNITS = {1: ("in", 25.4), 4: ("mm", 1.0), 5: ("cm", 10.0), 6: ("m", 1000.0)}
VERSIONS = ["R12", "R2000", "R2004", "R2007", "R2010", "R2013", "R2018"]
FINE = 0.002  # mm: how near its lines ezdxf is asked to come
DUST = 0.01  # mm: a thing with any line shorter than this isn't looked at: one says it is there, the other that it isn't
NEAR = 0.05  # mm: how far apart two sizes may be, for each flattens its curves by itself
GUESS = 0.2  # mm: how far a spline told only by its points may leave the straight lines between them, and nothing is said
ROUND = 3e-5  # m: how much shorter a circle is once it is flattened
SPAN = 4000  # so many points a spline has here from one of its knots to the next
SETTLED = 24  # points: what a spline does at its end is nothing anymore so far on


GUESSED = re.compile(r"(\d+) splines? told only by points .*? by as much as ([\d.]+) mm")


class Drawing:
    """A file with things in it, each on a layer of its own."""

    def __init__(self, rnd, name):
        self.rnd, self.unit = rnd, rnd.choice(list(UNITS))
        self.version = rnd.choice(VERSIONS)
        self.doc = ezdxf.new(self.version)
        self.doc.header["$INSUNITS"] = self.unit
        self.path = WORK / f"{name}.dxf"
        self.blocks = []
        self.rings = {}  # of closed splines, by layer: the points ezdxf takes for an open one

    def size(self):
        """Something between 1 mm and 20 m, in the drawing's unit."""
        return math.exp(self.rnd.uniform(0, math.log(20000))) / UNITS[self.unit][1]

    def points(self, count, size):
        return [(self.rnd.uniform(-size, size), self.rnd.uniform(-size, size)) for _ in range(count)]

    def draw(self, space, layer, inside=False):
        """One thing of any kind there."""
        rnd, size = self.rnd, self.size() if not inside else self.rnd.uniform(1, 100)
        x, y = self.points(1, size * 3)[0]
        look = {"layer": layer}
        kinds = ["line", "arc", "circle", "old polyline"]
        if self.version != "R12":
            kinds += ["polyline", "ellipse", "spline", "weighted spline", "points", "points with tangents"]
            if not inside:
                kinds.append("ring")
        if self.blocks:
            kinds += ["block"] * 4
        kind = rnd.choice(kinds)
        if kind in ("arc", "circle", "polyline", "old polyline", "block") and rnd.random() < 0.3:
            look["extrusion"] = (0, 0, -1)  # it faces down
        angles = rnd.uniform(-360, 360), rnd.uniform(-360, 720)
        if kind == "line":
            space.add_line(*self.points(2, size), dxfattribs=look)
        elif kind == "arc":
            space.add_arc((x, y), size, *angles, dxfattribs=look)
        elif kind == "circle":
            space.add_circle((x, y), size, dxfattribs=look)
        elif kind in ("polyline", "old polyline"):
            corners = [(*at, rnd.choice([0, 0, rnd.uniform(-3, 3)])) for at in self.points(rnd.randint(2, 9), size)]
            add = space.add_lwpolyline if kind == "polyline" else space.add_polyline2d
            add(corners, format="xyb", close=rnd.random() < 0.5, dxfattribs=look)
        elif kind == "ellipse":
            along = rnd.uniform(0, math.tau)
            if rnd.random() < 0.3:
                look["extrusion"] = (0, 0, -1)
            space.add_ellipse(
                (x, y),
                (size * math.cos(along), size * math.sin(along)),
                rnd.uniform(0.02, 1),
                *((0, math.tau) if rnd.random() < 0.4 else (math.radians(one) for one in angles)),
                dxfattribs=look,
            )
        elif kind in ("spline", "weighted spline"):
            degree = rnd.choice([2, 3, 3, 3, 5])
            control = [(*at, 0) for at in self.points(rnd.randint(degree + 1, 12), size)]
            line = space.add_spline(dxfattribs=look)
            if kind == "spline":
                rnd.choice([line.set_open_uniform, line.set_uniform, line.set_closed])(control, degree=degree)
            else:
                make = rnd.choice([line.set_open_rational, line.set_uniform_rational, line.set_closed_rational])
                make(control, [rnd.uniform(0.2, 5) for _ in control], degree=degree)
        elif kind == "block":
            name, reach = rnd.choice(self.blocks)
            scale = size / reach * rnd.choice([1, 1, -1])
            look |= {
                "xscale": scale,
                "yscale": abs(scale) * rnd.choice([1, 1, 1, rnd.uniform(0.2, 3)]) * rnd.choice([1, -1]),
                "rotation": rnd.choice([0, 90, rnd.uniform(-180, 180)]),
            }
            if rnd.random() < 0.3:
                look |= {"column_count": rnd.randint(1, 3), "row_count": rnd.randint(1, 3)}
                look |= {"column_spacing": size * rnd.uniform(0.5, 3), "row_spacing": -size * rnd.uniform(0.5, 3)}
            space.add_blockref(name if rnd.random() < 0.7 else name.lower(), (x, y), dxfattribs=look)
            return reach * 40
        else:
            through = self.points(rnd.randint(2 if kind != "ring" else 3, 12), size)
            line = space.add_spline(through, dxfattribs=look)
            if kind == "points with tangents":
                for end in ("start_tangent", "end_tangent"):
                    line.dxf.set(end, Vec3.from_angle(rnd.uniform(0, math.tau), rnd.uniform(0.1, 30)))
            if kind == "ring":
                line.closed = True
                self.rings[layer] = through
        return size * 10

    def fill(self):
        for number in range(self.rnd.randint(0, 3)):
            name = f"Part {number}"
            block = self.doc.blocks.new(name, base_point=self.points(1, 50)[0])
            reach = max(self.draw(block, "0", True) for _ in range(self.rnd.randint(1, 3)))
            self.blocks.append((name, reach))
        space = self.doc.modelspace()
        layers = [f"L{number}" for number in range(self.rnd.randint(6, 14))]
        for layer in layers:
            self.doc.layers.add(layer)
            self.draw(space, layer)
        self.doc.saveas(self.path)
        return layers


def along(knots, control, weights, degree, first, last):
    """A spline between two of its knots, as scipy has it: a line of many points."""
    weighted = np.column_stack([np.asarray(control)[:, :2] * np.reshape(weights, (-1, 1)), weights])
    line = scipy.interpolate.BSpline(knots, weighted, degree)
    stops = np.unique(knots[first : last + 1])
    at = [np.linspace(a, b, SPAN, endpoint=False) for a, b in pairwise(stops)]
    out = line(np.concatenate([*at, stops[-1:]]))
    return out[:, :2] / out[:, 2:]


def of_spline(spline):
    if spline.control_point_count():
        many, degree = spline.control_point_count(), spline.dxf.degree
        weights = list(spline.weights) or [1.0] * many
        return along(np.array(spline.knots), spline.control_points, weights, degree, degree, many)
    line = spline.construction_tool()
    return along(np.array(line.knots()), line.control_points, [1.0] * line.count, 3, 3, line.count)


def ring(points):
    """A closed spline: once round, of one that has gone round often enough and goes on as long."""
    many = len(points)
    before = math.ceil(SETTLED / many)
    line = fit_points_to_cad_cv(points * (2 * before + 1) + points[:1])
    first = 3 + before * many
    return along(np.array(line.knots()), line.control_points, [1.0] * line.count, 3, first, first + many)


def flat(entity, fine):
    """
    What it draws, line after line: each a list of its points, and whether it is a spline of which no more is told than the
    points it goes through. Rows and columns are laid down in the block they stand in.
    """
    kind = entity.dxftype()
    if kind == "INSERT":
        for one in entity.multi_insert() if entity.mcount > 1 else [entity]:
            matrix, scale = one.matrix44(), max(abs(one.dxf.xscale), abs(one.dxf.yscale))
            at, x, y = (np.array(tuple(corner))[:2] for corner in matrix.transform_vertices([(0, 0), (1, 0), (0, 1)]))
            for inner in one.block():
                for line, guessed in flat(inner, fine / scale):
                    yield at + line[:, :1] * (x - at) + line[:, 1:] * (y - at), guessed
    elif kind in ("LWPOLYLINE", "POLYLINE"):
        for piece in entity.virtual_entities():
            yield from flat(piece, fine)
    elif kind == "SPLINE":
        yield of_spline(entity), not entity.control_point_count()
    elif kind == "LINE":
        yield np.array([entity.dxf.start, entity.dxf.end])[:, :2], False
    else:
        yield np.array([(at.x, at.y) for at in entity.flattening(fine)]), False


def length(line):
    return np.hypot(*np.diff(line, axis=0).T).sum()


def off(line):
    """How far a spline leaves the straight lines between the points it goes through."""
    begins = line[:-1:SPAN]
    along = line[SPAN::SPAN] - begins
    there = line[:-1].reshape(-1, SPAN, 2) - begins[:, None]
    part = np.clip((there * along[:, None]).sum(axis=2) / (along**2).sum(axis=1)[:, None], 0, 1)
    return np.hypot(*(there - part[..., None] * along[:, None]).T).max()


def part(seed, count):
    WORK.mkdir(exist_ok=True)
    rnd, wrong, kinds = random.Random(seed), [], {}
    guesses = 0
    with Server() as server:
        for number in range(count):
            drawing = Drawing(rnd, f"drawing-{seed}")
            layers = drawing.fill()
            unit, mm = UNITS[drawing.unit]
            there = {one.dxf.layer: one for one in ezdxf.readfile(drawing.path).modelspace()}
            for layer in layers:
                entity = there[layer]
                drawn = [(ring(drawing.rings[layer]), True)] if layer in drawing.rings else flat(entity, FINE / mm)
                drawn = [(line * mm, guessed) for line, guessed in drawn]
                lines = [line for line, _ in drawn]
                if min(map(length, lines)) < DUST:
                    continue
                wide, high = np.ptp(np.concatenate(lines), axis=0)
                long = sum(map(length, lines)) / 1000
                offs = [off(line) for line, guessed in drawn if guessed]
                said = server.call("check_dxf", path=str(drawing.path), unit=unit, cutLayers=layer)
                kind = entity.dxftype()
                kinds[kind] = kinds.get(kind, 0) + 1
                name = f"{seed}/{number} {drawing.version} {unit} {layer} {kind}"
                if "refused" in said:
                    wrong.append(f"{name}: {said['refused']}")
                    continue
                told = said.get("widthMm", 0), said.get("heightMm", 0), said.get("cutMetres", 0)
                wider, longer = max(abs(told[0] - wide), abs(told[1] - high)), abs(told[2] - long)
                if wider > NEAR or longer > 0.006 + 2e-4 * long + ROUND * len(lines):
                    wrong.append(f"{name}: {told}, ezdxf {wide:.2f}, {high:.2f}, {long:.2f}")
                guess = GUESSED.search(" ".join(said.get("problems", [])))
                many, most = (int(guess[1]), float(guess[2])) if guess else (0, 0)
                guesses += many
                least, all_ = (sum(one > GUESS * by for one in offs) for by in (1.1, 0.9))
                if not least <= many <= all_ or many and abs(most - max(offs)) > 0.06 + 0.001 * most:
                    wrong.append(f"{name}: {many} splines guessed, by {most}; {least}, by {max(offs, default=0):.2f}")
                if len(said["layers"]) != len(layers):
                    wrong.append(f"{name}: {len(said['layers'])} layers of {len(layers)}")
    return {"drawings": count, "guesses": guesses, "kinds": kinds, "wrong": wrong}


if __name__ == "__main__":
    if len(sys.argv) > 2:
        print(json.dumps(part(int(sys.argv[1]), int(sys.argv[2])), ensure_ascii=False))
        sys.exit()
    began = time.time()
    parts = side_by_side(PARTS)
    kinds = {}
    for one in parts:
        for kind, many in one["kinds"].items():
            kinds[kind] = kinds.get(kind, 0) + many
    receipt(
        "drawings",
        [one for part in parts for one in part["wrong"]],
        began,
        ezdxf=ezdxf.__version__,
        drawings=sum(one["drawings"] for one in parts),
        things=sum(kinds.values()),
        kinds=dict(sorted(kinds.items())),
        guessed=sum(one["guesses"] for one in parts),
    )
