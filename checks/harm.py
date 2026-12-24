# /// script
# requires-python = ">=3.12"
# dependencies = ["psutil"]
# ///
"""
Small PDFs that say very much, up to 60 MB of drawing in some 100 KB: each has to be looked through or given up by itself, in
its time and its room, and the server has to answer as ever afterwards, with what it took given back.

    uv run checks/harm.py                   all of them, four at once
    uv run checks/harm.py joins             one
"""

import json
import sys
import threading
import time
import zlib

import psutil
from common import WORK, Server, pdf, receipt, side_by_side

M = 1000000
MOST_SECONDS = 130  # a look ends after 120 s
MOST_MB = 2600  # and once it has taken 1 GB that is still in use, looked at only from time to time
LEFT_MB = 300

DRAWINGS = {
    "rectangles": lambda: b"0 0 0 1 k " + b"0 0 300 9 re " * (4 * M) + b"f",
    "bends": lambda: b"0 0 0 1 k 0 0 m " + b"-900 -900 1900 1900 0 9 c " * (2 * M) + b"f",
    "joins": lambda: b"0 0 0 1 K 9 w 1 j 0 0 m " + b"300 5 l 0 0 l " * M + b"S",
    "dots": lambda: b"0 0 0 1 K 300 w 1 J 0 0 m " + b"0 0 l 0 9 m " * (2 * M) + b"S",
    "bent lines": lambda: b"0 0 0 1 K 9 w 1 j 0 0 m " + b"-900 -900 1900 1900 0 9 c " * M + b"S",
    "frames": lambda: (b"0 0 m " + b"300 9 l 9 200 l " * 100000 + b"h W n ") * 10 + b"0 0 0 1 k 0 0 300 200 re f",
    "stripes": lambda: b"".join(b"%.3f g 0 %.3f 300 .03 re f " % (i % 9 / 9, i * 0.03) for i in range(M)),
    "lines": lambda: b"0 0 0 1 K 9 w " + b"0 0 m 300 200 l S " * (M // 5),
    "contours": lambda: b"0 0 0 1 K 9 w " + b"0 0 m 300 200 l " * M + b"S",
}


def file(drawing, high):
    packed = zlib.compress(drawing, 9)
    boxes = b"/MediaBox [0 0 300 %d] /TrimBox [9 9 291 %d] /BleedBox [0 0 300 %d]" % (high, high - 9, high)
    return pdf(
        [
            b"<< /Type /Catalog /Pages 2 0 R >>",
            b"<< /Type /Pages /Count 1 /Kids [3 0 R] >>",
            b"<< /Type /Page /Parent 2 0 R %s /Contents 4 0 R >>" % boxes,
            b"<< /Filter /FlateDecode /Length %d >>\nstream\n%s\nendstream" % (len(packed), packed),
        ]
    )


def one(name):
    path = WORK / f"harm_{name.replace(' ', '_')}.pdf"
    path.write_bytes(file(DRAWINGS[name](), 14000 if name == "stripes" else 200))
    plain = WORK / f"plain_{name.replace(' ', '_')}.pdf"
    plain.write_bytes(file(b"0 0 0 1 k 0 0 300 200 re f", 200))
    with Server() as server:
        process, peak, over = psutil.Process(server.pid), 0, threading.Event()

        def watch():
            nonlocal peak
            while not over.wait(0.02):
                peak = max(peak, process.memory_info().private)
                if peak > 9e9:  # before it takes all of the PC's
                    process.kill()

        watching = threading.Thread(target=watch, daemon=True)
        watching.start()
        began = time.time()
        answer = server.call("check_pdf", path=str(path))
        took = time.time() - began
        after = server.call("check_pdf", path=str(plain))
        time.sleep(3)
        left = process.memory_info().private
        over.set()
        watching.join()
        said = answer.get("refused") or f"looked through: {len(answer.get('problems', []))} problems"
        said = said.split("can't be read as a PDF: ")[-1]
        told = {"kb": round(path.stat().st_size / 1024), "seconds": round(took, 1), "most_mb": peak >> 20, "left_mb": left >> 20}
        wrong = [f"{name}: {told}, {said}"] if took > MOST_SECONDS or peak >> 20 > MOST_MB or left >> 20 > LEFT_MB else []
        wrong += [] if after.get("clean") else [f"{name}: a plain file afterwards: {after}"]
        print(json.dumps({"name": name, **told, "said": said, "wrong": wrong, "version": server.version}))


def main():
    began = time.time()
    WORK.mkdir(exist_ok=True)
    if len(sys.argv) > 1:
        one(sys.argv[1])
        return
    parts = side_by_side([[name] for name in DRAWINGS], at_once=4)
    receipt(
        "harm",
        [each for part in parts for each in part.pop("wrong")],
        began,
        what="small PDFs that say very much: how long check_pdf looks at each and how much memory it takes",
        version={part.pop("version") for part in parts}.pop(),
        files={part.pop("name"): part for part in parts},
    )


main()
