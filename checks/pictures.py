# /// script
# requires-python = ">=3.12"
# dependencies = ["numpy", "pillow"]
# ///
"""
What check_pdf says of the data of random pictures, packed in every way a PDF has: nothing of a whole one, and that it is
damaged of one that is cut off before its last dot. How often it tells of a few bytes that are others is counted only.

    uv run checks/pictures.py                   the pictures the receipt counts
    uv run checks/pictures.py cut 7 100         a hundred others, by a seed; or `whole`, or `spoiled`
"""

import base64
import collections
import io
import json
import random
import sys
import time
import zlib

import numpy as np
from common import WORK, Server, pdf, receipt, side_by_side
from PIL import Image

PARTS = [("whole", seed, 500) for seed in (1, 2, 3, 4)] + [("cut", 5, 1000), ("spoiled", 6, 1000)]
SPACES = {"gray": "Gray", "rgb": "RGB", "cmyk": "CMYK"}
PLAIN = ["Flate", "Flate", "LZW", "RunLength", "ASCII85", "ASCIIHex", ""]


class Pictures:
    """Random pictures with soft and sharp parts, each with what a PDF says of it and how many bytes its rows need."""

    def __init__(self, seed):
        self.rnd, self.rng = random.Random(seed), np.random.default_rng(seed)

    def dots(self, w, h, parts):
        rnd, rng = self.rnd, self.rng
        y, x = np.mgrid[0:h, 0:w]
        layers = []
        for _ in range(parts):
            a, b, c = rng.uniform(-3, 3, 3)
            one = 127 + 120 * np.sin(a * x / max(8, w) * 3 + b * y / max(8, h) * 3 + c)
            for _ in range(rnd.randint(0, 4)):
                x0, y0 = rnd.randrange(w), rnd.randrange(h)
                one[y0 : y0 + rnd.randint(1, h), x0 : x0 + rnd.randint(1, w)] = rnd.choice([0, 255, rnd.randint(0, 255)])
            layers.append(one)
        grain = rng.normal(0, rnd.choice([0, 0, 4]), (h, w, parts))
        return np.clip(np.stack(layers, -1) + grain, 0, 255).astype(np.uint8)

    def next(self):
        rnd = self.rnd
        w, h = (rnd.choice([1, 7, 8, 9, 16, 17, 33, rnd.randint(1, 250), rnd.randint(1, 250)]) for _ in range(2))
        kind = rnd.choice(["gray", "rgb", "cmyk"])
        made = self.photo if rnd.random() < 0.4 else self.rows
        said, way, data, long = made(w, h, kind, {"gray": 1, "rgb": 3, "cmyk": 4}[kind])
        return f"/Width {w} /Height {h} {said}", way, data, long

    def photo(self, w, h, kind, parts):
        rnd = self.rnd
        dots = self.dots(w, h, parts)
        how = {"quality": rnd.choice([30, 75, 90, 95]), "progressive": rnd.random() < 0.5, "optimize": rnd.random() < 0.5}
        how |= {"subsampling": rnd.choice([0, 1, 2])} if parts == 3 else {}
        how |= {"restart_marker_blocks": rnd.choice([1, 5])} if rnd.random() < 0.5 else {}
        whole = io.BytesIO()
        Image.frombytes({1: "L", 3: "RGB", 4: "CMYK"}[parts], (w, h), dots.tobytes()).save(whole, "JPEG", **how)
        said = f"/ColorSpace /Device{SPACES[kind]} /BitsPerComponent 8 /Filter /DCTDecode"
        return said + (" /Decode [1 0 1 0 1 0 1 0]" if parts == 4 else ""), "JPEG", whole.getvalue(), None

    def rows(self, w, h, kind, parts):
        rnd = self.rnd
        what, way = rnd.choice(["plain", "plain", "table", "stencil"]), rnd.choice(PLAIN)
        bits = 1 if what == "stencil" else rnd.choice([1, 2, 4, 8] if what == "table" else [1, 2, 4, 8, 8, 8, 16])
        parts_here = parts if what == "plain" else 1
        most = (1 << bits) - 1
        if what == "table":
            colours = rnd.randint(1, 1 << bits)
            table = self.rng.integers(0, 256, (colours, parts)).astype(np.uint8).tobytes().hex()
            said, most = (
                f"/ColorSpace [/Indexed /Device{SPACES[kind]} {colours - 1} <{table}>] /BitsPerComponent {bits}",
                colours - 1,
            )
        elif what == "stencil":
            said = "/ImageMask true /BitsPerComponent 1"
        else:
            said = f"/ColorSpace /Device{SPACES[kind]} /BitsPerComponent {bits}"
        numbers = (self.dots(w, h, parts_here) / 255 * most).round().astype(int).reshape(h, -1)
        # The numbers of a row, each so many bits, one after the other.
        rows = [np.packbits((row[:, None] >> np.arange(bits)[::-1] & 1).astype(np.uint8)).tobytes() for row in numbers]
        dot, how = (parts_here * bits + 7) // 8, rnd.choice([1, 1, 2, 10, 11, 12, 13, 14, 15])
        if way not in ("Flate", "LZW") or how == 2 and bits != 8:
            how = 1
        raw = differences(rows, how, dot, rnd)
        if how > 1:
            said += f" /DecodeParms << /Predictor {how} /Colors {parts_here} /BitsPerComponent {bits} /Columns {w} >>"
        return said + (f" /Filter /{way}Decode" if way else ""), way or "as it is", PACK[way](raw), len(raw)


def differences(rows, how, dot, rnd):
    """Rows as a predictor has them: 2, each dot less the one before it; from 10 on the five ways of a PNG."""
    if how == 1:
        return b"".join(rows)
    told, above = bytearray(), bytes(len(rows[0]))
    for row in rows:
        way = 1 if how == 2 else how - 10 if how < 15 else rnd.randrange(5)
        told += b"" if how == 2 else bytes([way])
        for i, value in enumerate(row):
            left, up, corner = (row[i - dot], above[i], above[i - dot]) if i >= dot else (0, above[i], 0)
            guess = left + up - corner
            nearest = min((abs(guess - left), 0, left), (abs(guess - up), 1, up), (abs(guess - corner), 2, corner))[2]
            told.append((value - [0, left, up, (left + up) // 2, nearest][way]) & 255)
        above = row
    return bytes(told)


def lzw(data):
    table, bits, codes, here = {bytes([i]): i for i in range(256)}, 9, [(256, 9)], b""
    entries = 258
    for one in data:
        longer = here + bytes([one])
        if longer in table:
            here = longer
            continue
        codes.append((table[here], bits))
        here = bytes([one])
        if entries == 4094:
            codes.append((256, bits))
            table, bits, entries = {bytes([i]): i for i in range(256)}, 9, 258
            continue
        table[longer] = entries
        entries += 1
        bits += entries == 1 << bits
    codes += [(table[here], bits), (257, bits)]
    whole = "".join(f"{code:0{bits}b}" for code, bits in codes)
    return int(whole.ljust(-(-len(whole) // 8) * 8, "0"), 2).to_bytes(-(-len(whole) // 8), "big")


def run_length(data):
    told, i = bytearray(), 0
    while i < len(data):
        j = i
        while j < len(data) and j - i < 128 and data[j] == data[i]:
            j += 1
        if j - i > 1:
            told += bytes([257 - (j - i), data[i]])
        else:
            while j < len(data) and j - i < 128 and data[j] != data[j - 1]:
                j += 1
            told += bytes([j - i - 1]) + data[i:j]
        i = j
    return bytes(told) + b"\x80"


PACK = {
    "Flate": zlib.compress,
    "LZW": lzw,
    "RunLength": run_length,
    "ASCII85": lambda data: base64.a85encode(data) + b"~>",
    "ASCIIHex": lambda data: data.hex().encode() + b">",
    "": bytes,
}


def whole_yet(way, data, long):
    """Whether what is left of the data still has every dot: then it is no fault that it was cut off."""
    if way == "Flate":
        return len(zlib.decompressobj().decompress(data)) >= long
    if way == "RunLength":
        count = i = 0
        while i < len(data) and data[i] != 128:
            run = data[i] + 1 if data[i] < 128 else 257 - data[i]
            count += run if data[i] > 128 else min(run, len(data) - i - 1)
            i += 2 if data[i] > 128 else 1 + run
        return count >= long
    if way == "ASCII85":
        return len(data.split(b"~")[0].replace(b"z", b"!!!!!")) >= -(-long * 5 // 4)
    if way == "ASCIIHex":
        return len(data) >= 2 * long - 1  # a last digit that is missing is a 0 (ISO 32000, 7.4.2)
    return way == "as it is" and len(data) >= long


def file(said, data):
    page = b"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 100 100] /Contents 4 0 R /Resources << /XObject << /P 5 0 R >> >> >>"
    content, photo = b"q 100 0 0 100 0 0 cm /P Do Q", f"<< /Type /XObject /Subtype /Image {said} /Length {len(data)} >>"
    streams = [
        b"<< /Length %d >>\nstream\n%s\nendstream" % (len(content), content),
        photo.encode() + b"\nstream\n" + data + b"\nendstream",
    ]
    return pdf([b"<< /Type /Catalog /Pages 2 0 R >>", b"<< /Type /Pages /Count 1 /Kids [3 0 R] >>", page, *streams])


def main():
    began = time.time()
    WORK.mkdir(exist_ok=True)
    if len(sys.argv) == 1:
        parts = side_by_side(PARTS)
        receipt(
            "pictures",
            [one for part in parts for one in part["wrong"]],
            began,
            what="what check_pdf says of the data of random pictures: whole, cut off, and with a few bytes that are others",
            version=parts[0]["version"],
            whole=sum(part["pictures"] for part, (how, *_) in zip(parts, PARTS, strict=True) if how == "whole"),
            **{f"told_when_{how}": part["told"] for part, (how, *_) in zip(parts, PARTS, strict=True) if how != "whole"},
        )
    how, seed, count = sys.argv[1], int(sys.argv[2]), int(sys.argv[3])
    pictures, wrong, told, all_of = Pictures(seed), [], collections.Counter(), collections.Counter()
    rnd, path = random.Random(-seed), WORK / f"picture_{seed}.pdf"
    with Server() as server:
        for number in range(count):
            said, way, data, long = pictures.next()
            must = False
            if how == "cut":
                data = data[: max(1, int(len(data) * rnd.uniform(0.05, 0.98)))]
                must = not whole_yet(way, data, long)
            elif how == "spoiled":
                at, bad = rnd.randrange(len(data) // 4, len(data)), rnd.randbytes(rnd.randint(4, 16))
                data = (data[:at] + bad + data[at + len(bad) :])[: len(data)]
            path.write_bytes(file(said, data))
            answer = server.call("check_pdf", path=str(path))
            damaged = any("damaged" in one for one in answer.get("problems", []))
            if "refused" in answer or damaged and how == "whole" or must and not damaged:
                wrong.append(
                    f"{how} {seed} {number}, {way}, {said[:60]}: {answer.get('refused') or answer.get('problems', 'nothing')}"
                )
                (WORK / f"picture_{how}_{seed}_{number}.pdf").write_bytes(path.read_bytes())
            if how != "cut" or must:
                all_of[way] += 1
                told[way] += damaged
        ways = {way: f"{told[way]} of {all_of[way]}" for way in sorted(all_of)}
        print(json.dumps({"pictures": count, "told": ways, "wrong": wrong, "version": server.version}))


main()
