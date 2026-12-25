# /// script
# requires-python = ">=3.12"
# dependencies = ["numpy", "pillow"]
# ///
"""
What check_pdf says of pages that are one photo up to the cut line, with a bleed made of it at each side as people make one: a
strip of it turned over, its last row drawn out, the photo itself going on. Good ones may not be called bad, however fine or
packed; one that is plainly made of something else has to be told, on that side alone. The photos are made here: clouds of all
sizes with some hard edges in them, which is what photographs are like in numbers.

    uv run checks/photos.py                 the pages the receipt counts
    uv run checks/photos.py 7 40            forty others, by a seed
    uv run checks/photos.py 7 40 12         the 12th of them alone, with all that is said of it
"""

import io
import json
import re
import sys
import time
import zlib

import numpy as np
from common import WORK, Server, pdf, receipt, side_by_side
from PIL import Image, ImageDraw, ImageFilter

EACH, SEEDS = 45, 10
BLEED, PT = 3, 72 / 25.4
SIDES = ["bottom", "right", "top", "left"]  # as each comes to lie below when the page is turned by quarters
GOOD = ["turned over", "drawn out", "goes on", "half as fine", "blurred", "a dot off"]
WRONG = ["another photo", "one colour", "its other side"]
PLAIN = 0.6  # as different, all three colours together, 0 to 1 each, as two sides of a line are for anybody


def photo(rng, wide, high):
    """The dots of something like a photograph."""
    y, x = np.fft.fftfreq(high)[:, None], np.fft.rfftfreq(wide)[None]
    far = np.maximum(np.hypot(y, x), 1 / max(wide, high))

    def clouds(even):
        found = np.fft.irfft2(np.fft.rfft2(rng.normal(size=(high, wide))) / far**even, (high, wide))
        return (found - found.mean()) / found.std()

    light, even = np.zeros((high, wide)), rng.uniform(1, 1.5)
    canvas = Image.new("F", (wide, high))
    for _ in range(rng.integers(0, 5)):  # a roof, a wall
        corners = [(rng.uniform(-0.2, 1.2) * wide, rng.uniform(-0.2, 1.2) * high) for _ in range(rng.integers(3, 6))]
        ImageDraw.Draw(canvas).polygon(corners, fill=rng.uniform(-2, 2))
    light = clouds(even) + np.asarray(canvas)
    dots = [rng.uniform(0.25, 0.75) + rng.uniform(0.08, 0.2) * light + rng.uniform(0, 0.08) * clouds(even) for _ in range(3)]
    return (np.clip(np.stack(dots, -1), 0, 1) * 255).astype(np.uint8)


def strip(how, rng, a, more, other):
    """What is laid under the photo `a`, as many rows as the bleed is high; `more`: how it goes on there; `other`: another one."""
    deep = len(more)
    over = a[::-1][:deep]
    if how == "drawn out":
        return np.repeat(a[-1:], deep, axis=0)
    if how == "goes on":
        return more
    if how == "half as fine":
        return np.asarray(Image.fromarray(over).resize((a.shape[1] // 2, max(1, deep // 2)), Image.LANCZOS))
    if how == "blurred":
        return np.asarray(Image.fromarray(np.ascontiguousarray(over)).filter(ImageFilter.GaussianBlur(rng.uniform(1, 3))))
    if how == "a dot off":
        return np.roll(a[::-1][1 : deep + 1], 1, axis=1)
    if how == "another photo":
        return np.asarray(Image.fromarray(other[:deep]).resize((a.shape[1], deep)))
    if how == "one colour":
        return np.full((deep, a.shape[1], 3), rng.integers(0, 256, 3), np.uint8)
    if how == "its other side":
        return a[:deep]
    return over


def has_edge(one, more, each):
    """
    Whether the photo has an edge of its own along the cut for a mm, of `each` dots: half a mm off it, or four dots, as a square
    of eight is looked at whole, it is another.
    """
    half, wide = max(4, round(each / 2)), max(1, round(each))
    a, b = (
        np.stack([np.convolve(row[:, i], np.ones(wide) / wide, "same") for i in range(3)], -1)
        for row in (one[-half] / 255, more[half - 1] / 255)
    )
    apart = np.abs(a - b).sum(-1) > PLAIN
    return max(np.diff(np.flatnonzero(np.diff(np.concatenate(([0], apart.astype(int), [0])))))[::2], default=0) > each


def packed(rng, dots):
    """A picture of these dots, as JPEG or as they are."""
    dots, how = np.ascontiguousarray(dots), "/Filter /FlateDecode"
    if rng.random() < 0.7:
        whole = io.BytesIO()
        Image.fromarray(dots).save(whole, "JPEG", quality=int(rng.integers(60, 97)), subsampling=int(rng.integers(0, 3)))
        data, how = whole.getvalue(), "/Filter /DCTDecode"
    else:
        data = zlib.compress(dots.tobytes(), 1)
    size = f"/Width {dots.shape[1]} /Height {dots.shape[0]} /ColorSpace /DeviceRGB /BitsPerComponent 8"
    return f"<< /Subtype /Image {size} {how} /Length {len(data)} >>\nstream\n".encode() + data + b"\nendstream"


def looked_at(server, seed, number, aloud=False):
    """One page: what is wrong with what is said of it, and how many sides it had of each kind."""
    rng = np.random.default_rng([seed, number])
    w, h, dpi = float(rng.integers(40, 101)), float(rng.integers(40, 101)), float(rng.uniform(80, 320))
    dots = [round(one / 25.4 * dpi) for one in (w, h, BLEED)]
    whole = photo(rng, dots[0] + 2 * dots[2], dots[1] + 2 * dots[2])
    other, deep = photo(rng, 300, 300), dots[2]
    a = whole[deep:-deep, deep:-deep]
    pictures, places = [packed(rng, a)], [(w, h, 0, 0)]
    boxes = [(w, BLEED, 0, -BLEED), (BLEED, h, w, 0), (w, BLEED, 0, h), (BLEED, h, -BLEED, 0)]
    ways, judged = [], []
    bad = rng.integers(0, 8)  # the one side whose bleed is something else, if any: with more of them not all places are told
    for side, box in enumerate(boxes):
        # With that side below: the photo turned clockwise by quarters.
        one, there = np.rot90(a, -side), np.rot90(whole, -side)
        how, more = str(rng.choice(WRONG if side == bad else GOOD)), there[len(there) - deep :, deep:-deep]
        if how == "half as fine" and deep < 32:  # two squares of eight dots is the least anybody can tell anything by
            how = "turned over"
        laid = strip(how, rng, one, more, other)
        ways.append(how)
        if side == bad:
            judged.append(bool(np.median(np.abs(one[-deep:].mean(0) - laid.mean(0)).sum(-1)) / 255 > PLAIN))
        else:
            judged.append(how not in ("goes on", "drawn out") or not bool(has_edge(one, laid, dpi / 25.4)))
        pictures.append(packed(rng, np.rot90(laid, side)))
        places.append(box)

    words = "\n".join(f"q {a:g} 0 0 {b:g} {x:g} {y:g} cm /P{i} Do Q" for i, (a, b, x, y) in enumerate(places)).encode()
    words = f"{PT:.6f} 0 0 {PT:.6f} {BLEED * PT:.4f} {BLEED * PT:.4f} cm\n".encode() + words
    trim = " ".join(f"{one * PT:.4f}" for one in (BLEED, BLEED, w + BLEED, h + BLEED))
    sheet = " ".join(f"{one * PT:.4f}" for one in (0, 0, w + 2 * BLEED, h + 2 * BLEED))
    names = " ".join(f"/P{i} {i + 5} 0 R" for i in range(len(pictures)))
    data = pdf([
        b"<< /Type /Catalog /Pages 2 0 R >>",
        b"<< /Type /Pages /Count 1 /Kids [3 0 R] >>",
        f"<< /Type /Page /Parent 2 0 R /MediaBox [{sheet}] /BleedBox [{sheet}] /TrimBox [{trim}] /Contents 4 0 R "
        f"/Resources << /XObject << {names} >> >> >>".encode(),
        f"<< /Length {len(words)} >>\nstream\n".encode() + words + b"\nendstream",
        *pictures,
    ])  # fmt: skip
    path = WORK / f"photo_{seed}_{number if aloud else 'now'}.pdf"
    path.write_bytes(data)
    answer = server.call("check_pdf", path=str(path), size=f"{w:g}x{h:g}", bleed=BLEED)
    if aloud:
        print(path, dict(zip(SIDES, ways, strict=True)), json.dumps(answer, indent=1), sep="\n")
    said = " ".join(answer.get("problems", [str(answer)] if "refused" in answer else []))
    wrong = [
        f"{side} {'is' if side in said else 'is not'} told, whose bleed is {how}: {said}"
        for side, how, is_judged in zip(SIDES, ways, judged, strict=True)
        if is_judged and (side in said) == (how in GOOD)
    ]
    if said and not re.search("|".join(SIDES), said):
        wrong.append(said)
    other = int(bad < 4 and judged[bad])
    return wrong, sum(judged) - other, other


def main():
    began = time.time()
    WORK.mkdir(exist_ok=True)
    if len(sys.argv) > 1:
        seed, numbers = int(sys.argv[1]), range(int(sys.argv[2]))
        with Server() as server:
            if len(sys.argv) > 3:
                print(*looked_at(server, seed, int(sys.argv[3]), aloud=True)[0], sep="\n")
                return
            found = [looked_at(server, seed, number) for number in numbers]
            wrong = [f"{seed} {number}: {one}" for number, (some, *_) in zip(numbers, found, strict=True) for one in some]
            good, other = (sum(one[i] for one in found) for i in (1, 2))
            print(json.dumps({"wrong": wrong, "good": good, "other": other, "version": server.version}))
        return
    parts = side_by_side([(seed, EACH) for seed in range(1, SEEDS + 1)], at_once=10)
    receipt(
        "photos",
        [one for part in parts for one in part["wrong"]],
        began,
        what="what check_pdf says of photos up to the cut line, with a bleed made of them on each side or of something else",
        version=parts[0]["version"],
        pages=EACH * SEEDS,
        good_sides=sum(part["good"] for part in parts),
        sides_plainly_made_of_something_else=sum(part["other"] for part in parts),
    )


main()
