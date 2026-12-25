# /// script
# requires-python = ">=3.12"
# dependencies = ["pymupdf"]
# ///
"""
What check_pdf makes of the PDFs in a folder, against what MuPDF does: that it always answers, how many pages there are and
how large, which files it calls broken though MuPDF shows them without a word, and what is drawn on them: the kinds of their
colours and their inks by name, how thin the thinnest line is, and how coarse the coarsest picture.

    uv run checks/pdfs.py FOLDER NAME       the receipt is docs/proofs/pdfs-NAME.json

Two folders were looked through: the tests of Mozilla's pdf.js (github.com/mozilla/pdf.js, test/pdfs, at 1086b4080466), files
of all kinds of programs, many of them broken; and 13 found on the web, 7 of which CorelDRAW 12 to 2026 had made.
"""

import collections
import hashlib
import json
import pathlib
import re
import sys
import time

import pymupdf
import seen
from common import Server, receipt, side_by_side

# Broken, though MuPDF doesn't say so: each was looked at by hand.
KNOWN = {
    "issue6541.pdf": "it draws a picture that isn't in it",
    "issue5954.pdf": "it writes in a font that isn't in it",
    "bug1669099.pdf": "it writes in a font that isn't in it",
    "issue17492.pdf": "it writes in a font that isn't in it",
    "issue21570.pdf": "it has a word without its numbers",
}
# Drawn otherwise by MuPDF: looked at by hand too.
OTHERWISE = {
    "transfer_maps.pdf": "a pattern that names no colour begins in black, as its page does; MuPDF takes the colour set just before",
    "vertical.pdf": "its lines lie on the very edge of the page, where nobody prints",
}
ENDLESS = {"tiling-pattern-tiny-steps-large.pdf"}  # MuPDF doesn't come to an end with these
FAULTS = ("it is broken", "its table of contents", "the data of a picture is damaged", "can't be read: it is damaged")
THIN = 0.0885  # a filled shape no thicker than a hairline counts as a line, which MuPDF has no word for
PATIENCE = 15  # s, for what is drawn in one file


def mupdf(path):
    """How many pages it has for MuPDF, the sizes they are shown in, mm, and whether it said something; None: it can't read it."""
    pymupdf.TOOLS.reset_mupdf_warnings()
    try:
        with pymupdf.open(str(path)) as document:
            # A shop can't use one with a lock, though whoever has it may read it.
            if document.needs_pass or not len(document) or document.metadata["encryption"]:
                return None
            sizes = set()
            for page in document:
                if path.name not in ENDLESS and page.number < 30:
                    page.get_pixmap(dpi=36)
                kind, unit = document.xref_get_key(page.xref, "UserUnit")
                mm = (float(unit) if kind in ("int", "real") else 1) * 25.4 / 72
                # A box ends where the paper does (ISO 32000), which PyMuPDF leaves to whoever asks; it counts from the paper's top.
                paper = pymupdf.Rect(page.mediabox.x0, 0, page.mediabox.x1, page.mediabox.height)
                box = page.trimbox & paper
                box = paper if box.is_empty else box
                sizes.add((box.width * mm, box.height * mm) if page.rotation % 180 == 0 else (box.height * mm, box.width * mm))
            return len(document), sizes, bool(pymupdf.TOOLS.mupdf_warnings()) or path.name in ENDLESS
    except (RuntimeError, ValueError, pymupdf.mupdf.FzErrorBase):
        return None


def drawn(path):
    """Everything MuPDF is told to draw in a file that is printed; None: it says that something is wrong, or takes too long."""
    pymupdf.TOOLS.reset_mupdf_warnings()
    began, all_of_it = time.time(), []
    with pymupdf.open(str(path)) as document:
        document.xref_set_key(document.pdf_catalog(), "AcroForm", "null")  # else it draws the fields anew
        by_hand = False
        for number in range(len(document)):
            page, looks = document[number], []
            by_hand |= any(font[2] == "Type3" for font in page.get_fonts())
            for note, *_ in page.annot_xrefs():
                flags = document.xref_get_key(note, "F")[1]
                if document.xref_get_key(note, "AP")[0] != "null" and flags.isdigit() and int(flags) & 6 == 4:
                    looks.append(f"{note} 0 R")  # it is printed, and has a look that MuPDF needn't make up
            document.xref_set_key(page.xref, "Annots", f"[{' '.join(looks)}]")
            all_of_it += [one for one in seen.things(document.reload_page(page)) if one.is_there]
            if time.time() - began > PATIENCE:
                return None
    return None if pymupdf.TOOLS.mupdf_warnings() else (all_of_it, by_hand)


def facts(answer, all_of_it, by_hand):
    """What is said of the colours, lines and pictures in a file, where it isn't so."""
    wrong = []
    told = set(answer.get("colors", {}))
    kinds = {kind for one in all_of_it if not one.is_white and (one.what != "text" or not by_hand) for kind in one.kinds}
    if kinds - told or not by_hand and told - kinds:  # letters that are drawings have colours MuPDF doesn't tell of
        wrong.append(f"colours {sorted(told)}, for MuPDF {sorted(kinds)}")

    lines = [one for one in all_of_it if one.what == "line" and one.kinds <= set(seen.KINDS)]
    thinnest = min((one.width for one in lines if not one.is_white), default=None)
    width = answer.get("thinnestLineMm")
    if thinnest is not None and (width is None or width > thinnest * 1.01 + 0.0015) and not by_hand:
        wrong.append(f"the thinnest line {width} mm, for MuPDF {thinnest:.3f}")
    elif width is not None and width > THIN and not any(abs(one.width - width) <= width * 0.01 + 0.0015 for one in lines):
        wrong.append(f"the thinnest line {width} mm, for MuPDF there is none")

    pictures = [
        one for one in all_of_it if one.dots > 4 and min(one.seen[2] - one.seen[0], one.seen[3] - one.seen[1]) * seen.MM > 1
    ]
    coarsest = min((one.dpi for one in pictures if not one.is_white), default=None)
    dpi = answer.get("lowestDpi")
    if (dpi is None) != (coarsest is None) or dpi is not None and abs(dpi - coarsest) > 1:
        wrong.append(f"the coarsest picture {dpi} dpi, for MuPDF {coarsest and round(coarsest, 1)}")
    return wrong


def looked_at(server, path, sums):
    """One file, held against MuPDF; what is wrong with what is said of it."""
    began = time.time()
    answer = server.call("check_pdf", path=str(path))
    sums["slowest"] = max(sums["slowest"], time.time() - began)
    other = mupdf(path)
    if "refused" in answer:
        why = re.sub(r"^.*?can't be (checked|read as a PDF): |\\.$", "", answer["refused"])
        sums["refused"][why] += 1
        return [f"{path.name}: refused, {why}, though MuPDF reads it"] if other and not other[2] else []
    if other is None:
        return []
    pages, sizes, spoken = other
    sums["pages"] += answer["pages"]
    wrong = []
    if answer["pages"] != pages and not spoken:
        wrong.append(f"{path.name}: {answer['pages']} pages, for MuPDF {pages}")
    for one, another in re.findall(r"([\d.]+) x ([\d.]+)", answer["sizeMm"]):
        if not any(abs(float(one) - w) < 0.11 and abs(float(another) - h) < 0.11 for w, h in sizes) and not spoken:
            wrong.append(f"{path.name}: {one} x {another} mm, for MuPDF {sorted(sizes)[:3]}")
    broken = [one for one in answer.get("problems", []) if any(fault in one for fault in FAULTS)]
    sums["broken"] += bool(broken)
    sums["silent"] += [path.name] if broken and not spoken else []
    if broken and not spoken and path.name not in KNOWN:
        wrong.append(f"{path.name}: {broken}, and MuPDF says nothing")
    if not broken and not spoken and path.name not in OTHERWISE and (what := drawn(path)):
        sums["drawn"] += 1
        sums["things"] += len(what[0])
        wrong += [f"{path.name}: {one}" for one in facts(answer, *what)]
    return wrong


def main():
    began = time.time()
    folder = pathlib.Path(sys.argv[1])
    files = sorted(folder.rglob("*.pdf"))
    if len(sys.argv) == 3:
        parts = side_by_side([(folder, part, 6) for part in range(6)])
        whole = hashlib.sha256(b"".join(hashlib.sha256(one.read_bytes()).digest() for one in files))
        refused = sum((collections.Counter(part["refused"]) for part in parts), collections.Counter())
        silent = sorted(name for part in parts for name in part["silent"])
        receipt(
            f"pdfs-{sys.argv[2]}",
            [one for part in parts for one in part["wrong"]],
            began,
            what="what check_pdf makes of other people's PDFs, against what MuPDF does",
            version=parts[0]["version"],
            against={"mupdf": pymupdf.mupdf_version},
            files=len(files),
            sha256_of_all=whole.hexdigest(),
            pages=sum(part["pages"] for part in parts),
            slowest_seconds=max(part["slowest"] for part in parts),
            refused=dict(refused),
            called_broken=sum(part["broken"] for part in parts),
            broken_though_mupdf_is_silent={name: KNOWN.get(name) for name in silent},
            held_to_what_is_drawn=sum(part["drawn"] for part in parts),
            things=sum(part["things"] for part in parts),
        )
    part, of = int(sys.argv[2]), int(sys.argv[3])
    sums, wrong = (
        {"slowest": 0, "refused": collections.Counter(), "pages": 0, "broken": 0, "silent": [], "drawn": 0, "things": 0},
        [],
    )
    with Server() as server:
        for path in files[part::of]:
            wrong += looked_at(server, path, sums)
        sums["slowest"] = round(sums["slowest"], 2)
        print(json.dumps({**sums, "wrong": wrong, "version": server.version}))


main()
