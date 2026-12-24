# /// script
# requires-python = ">=3.12"
# dependencies = ["pymupdf"]
# ///
"""
What check_pdf makes of the PDFs in a folder, against what MuPDF does: that it always answers, how many pages there are and
how large, and which files it calls broken though MuPDF shows them without a word.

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
from common import Server, receipt, side_by_side

# Broken, though MuPDF doesn't say so: each was looked at by hand.
KNOWN = {
    "issue6541.pdf": "it draws a picture that isn't in it",
    "issue5954.pdf": "it writes in a font that isn't in it",
    "bug1669099.pdf": "it writes in a font that isn't in it",
    "issue17492.pdf": "it writes in a font that isn't in it",
    "issue21570.pdf": "it has a word without its numbers",
}
ENDLESS = {"tiling-pattern-tiny-steps-large.pdf"}  # MuPDF doesn't come to an end with these
FAULTS = ("it is broken", "its table of contents", "the data of a picture is damaged", "can't be read: it is damaged")

pymupdf.TOOLS.mupdf_display_errors(False)
pymupdf.TOOLS.mupdf_display_warnings(False)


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
        )
    part, of = int(sys.argv[2]), int(sys.argv[3])
    sums, wrong = {"slowest": 0, "refused": collections.Counter(), "pages": 0, "broken": 0, "silent": []}, []
    with Server() as server:
        for path in files[part::of]:
            wrong += looked_at(server, path, sums)
        sums["slowest"] = round(sums["slowest"], 2)
        print(json.dumps({**sums, "wrong": wrong, "version": server.version}))


main()
