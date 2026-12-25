# /// script
# requires-python = ">=3.12"
# dependencies = ["numpy", "pikepdf", "pillow", "pymupdf"]
# ///
"""
What check_pdf says of a locked PDF that asks for no password: the same as of the file itself, and that it is locked. Random
pages (pages.py) are locked by qpdf in every way it knows. One that asks for a password can't
be read, and is no more than told so. Run by uv: `uv run --no-project checks/locks.py`; one: `locks.py SEED COUNT`.
"""

import json
import random
import sys
import time
import warnings

import pikepdf
from common import WORK, Server, receipt, side_by_side
from pages import Pdf, Scene

SEEDS, EACH = 6, 12
LOCKED = "a password locks it: what is on its pages can't be read, and a shop can't use it"
GUARDED = "it opens, but a password guards it against changes, and some programs of a shop refuse such a file: better without one"
UNPRINTED = "a password keeps it from being printed: export it without one"
COARSE = "a password keeps it from being printed as finely as it is: export it without one"

# What it is locked with: the version of the standard's lock, and by AES or by RC4.
WAYS = {
    "RC4, 40 bits": {"R": 2, "aes": False, "metadata": False},
    "RC4, 128 bits": {"R": 3, "aes": False, "metadata": False},
    "RC4 by name": {"R": 4, "aes": False, "metadata": False},
    "AES, 128 bits": {"R": 4, "aes": True, "metadata": True},
    "AES, 128 bits, its metadata open": {"R": 4, "aes": True, "metadata": False},
    "AES, 256 bits, the first way": {"R": 5, "aes": True, "metadata": True},
    "AES, 256 bits": {"R": 6, "aes": True, "metadata": True},
}


def without(said, words):
    """An answer but for those words, and whether they were in it."""
    said = json.loads(json.dumps(said))
    had = False
    for key in ("problems", "notes"):
        had |= words in said.get(key, [])
        said[key] = [one for one in said.get(key, []) if one != words]
    said.pop("clean", None)
    return said, had


def looked_at(server, seed, number, aloud=False):
    """What is wrong with what is said of a random page locked in each way."""
    rnd = random.Random(f"{seed} {number}")
    kept = WORK / f"lock_{seed}_{'now' if not aloud else number}"
    plain = kept.with_suffix(".pdf")
    plain.write_bytes(Pdf(Scene(rnd)).bytes())
    asked = {"bleed": 3}
    wrong = []
    with pikepdf.open(plain) as pdf:
        # Something of what is written as a text in it counts too: the standard it says it keeps.
        standard = rnd.random() < 0.3
        if standard:
            pdf.trailer.Info = pdf.make_indirect(pikepdf.Dictionary(GTS_PDFXVersion=pikepdf.String("PDF/X-4")))
        pdf.save(plain.with_stem(plain.stem + "_open"), static_id=True)
        plain = plain.with_stem(plain.stem + "_open")
        open_said = server.call("check_pdf", path=str(plain), **asked)
        for name, way in WAYS.items():
            finely, at_all = rnd.random() < 0.7, rnd.random() < 0.8
            allow = pikepdf.Permissions(
                print_highres=finely and at_all, print_lowres=at_all, modify_other=False, extract=rnd.random() < 0.5
            )
            packed = rnd.choice([pikepdf.ObjectStreamMode.generate, pikepdf.ObjectStreamMode.disable])
            is_shut = rnd.random() < 0.15
            path = kept.with_name(kept.name + "_locked.pdf")
            pdf.save(
                path,
                encryption=pikepdf.Encryption(owner="owner", user="user" if is_shut else "", allow=allow, **way),
                object_stream_mode=packed,
            )
            said = server.call("check_pdf", path=str(path), **asked)
            told = f"{name}, {packed.name}"
            if is_shut:
                if LOCKED not in said.get("problems", []) and "a password locks it" not in said.get("refused", ""):
                    wrong.append(f"{told}: it is shut, and what is said is {str(said)[:300]}")
                continue
            prints = finely and at_all or way["R"] == 2 and at_all
            words = UNPRINTED if not at_all else GUARDED if prints else COARSE
            if standard and prints:
                words = "it is locked, though without a password to open it, which PDF/X-4 has no room for"
            said, had = without(said, words)
            if standard and not prints:
                said, more = without(said, "it is locked, though without a password to open it, which PDF/X-4 has no room for")
                had &= more
            if not had:
                wrong.append(f"{told}: not told that {words}; {str(said)[:300]}")
            if said != without(open_said, "")[0]:
                wrong.append(f"{told}: {str(said)[:400]} instead of {str(without(open_said, '')[0])[:400]}")
    return wrong


def main():
    began = time.time()
    WORK.mkdir(exist_ok=True)
    warnings.simplefilter("ignore")
    if len(sys.argv) > 1:
        seed = int(sys.argv[1])
        with Server() as server:
            wrong = [f"{seed} {number}: {one}" for number in range(int(sys.argv[2])) for one in looked_at(server, seed, number)]
            print(json.dumps({"wrong": wrong, "version": server.version}))
        return
    parts = side_by_side([(seed, EACH) for seed in range(1, SEEDS + 1)], at_once=6)
    receipt(
        "locks",
        [one for part in parts for one in part["wrong"]],
        began,
        what="what check_pdf says of random pages locked by qpdf in each way, held to what it says of them open",
        version=parts[0]["version"],
        pages=SEEDS * EACH,
        ways=list(WAYS),
        files=SEEDS * EACH * len(WAYS),
    )


main()
