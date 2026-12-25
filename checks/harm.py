# /// script
# requires-python = ">=3.12"
# dependencies = ["psutil"]
# ///
"""
Small files that say very much: PDFs of up to 60 MB of drawing in some 100 KB, lists that name one another over and over,
tables of contents of a quarter of a billion entries, letters and drawings that have each other ten to the twentieth times,
DXFs whose blocks lie in each other a million times. The server is told that no call may take longer than SECONDS: each file has
to be looked through or given up by then, in its room, or at once when the call is taken back; the next call has to be answered
as ever, and what a look took given back.

    uv run checks/harm.py                   all of them, four at once
    uv run checks/harm.py joins             one
"""

import hashlib
import json
import struct
import sys
import threading
import time
import zlib

import psutil
from common import WORK, Server, pdf, receipt, side_by_side

M = 1000000
SECONDS = 20
OVER = 3  # so long after its time, or after it was taken back, a look may still take to end, s
# A look may hold 1 GB, and an eighth more of what isn't cleared yet; the server itself takes some 100 MB, and as Windows counts
# it .NET gives back what it no longer needs a while later.
MOST_MB = 1600
LEFT_MB = 400

# What one page draws, unpacked.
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
    "one text": lambda: b"BT (" + b"\\(" * (30 * M) + b") Tj ET",
    "one list": lambda: b"[" + b"1 " * (30 * M) + b"] 0 d",
}
PLAIN = b"0 0 0 1 k 0 0 300 200 re f"


def stream(data, more=b"", filters=b"/FlateDecode", packed=True):
    data = zlib.compress(data, 9) if packed else data
    return b"<< /Filter %s /Length %d %s >>\nstream\n%s\nendstream" % (filters, len(data), more, data)


def page(drawing, high=200, catalog=b"", resources=b"<< >>", more=()):
    """A page and whatever else is in the file, from object 5 on."""
    boxes = b"/MediaBox [0 0 300 %d] /TrimBox [9 9 291 %d] /BleedBox [0 0 300 %d]" % (high, high - 9, high)
    contents = drawing if drawing.startswith(b"<<") else stream(drawing)
    return pdf(
        [
            b"<< /Type /Catalog /Pages 2 0 R %s >>" % catalog,
            b"<< /Type /Pages /Count 1 /Kids [3 0 R] >>",
            b"<< /Type /Page /Parent 2 0 R %s /Contents 4 0 R /Resources %s >>" % (boxes, resources),
            contents,
            *more,
        ]
    )


def layers():
    """What a layer's being seen hangs on: twelve lists, each of which has the next one eight times."""
    lists = [b"[/And %s]" % (b"%d 0 R " % (8 + i) * 8) for i in range(11)] + [b"[/And 6 0 R 6 0 R]"]
    catalog = b"/OCProperties << /OCGs [6 0 R] /D << /OFF [] >> >>"
    more = [b"<< /Type /OCMD /VE 7 0 R >>", b"<< /Type /OCG /Name (on) >>", *lists]
    return page(PLAIN + b" /OC /L BDC 0 0 9 9 re f EMC", 200, catalog, b"<< /Properties << /L 5 0 R >> >>", more)


def switches():
    """30,000 times the same list of what is switched for print, which names 30,000 layers."""
    catalog = b"/OCProperties << /OCGs [5 0 R] /D << /AS [%s] >> >>" % (b"6 0 R " * 30000)
    usage = b"<< /Event /Print /Category [/Print] /OCGs [%s] >>" % (b"5 0 R " * 30000)
    return page(PLAIN, 200, catalog, more=[b"<< /Type /OCG /Name (a) >>", usage])


def fonts():
    """3,000 fonts with one list of 200,000 widths."""
    font = b"<< /Type /Font /Subtype /TrueType /BaseFont /A%d /FirstChar 0 /LastChar 199999 /Widths 5 0 R >>"
    named = b" ".join(b"/F%d %d 0 R" % (i, 6 + i) for i in range(3000))
    text = b"BT " + b"".join(b"/F%d 9 Tf (a) Tj " % i for i in range(3000)) + b"ET"
    more = [b"[%s]" % (b"9 " * 200000)] + [font % i for i in range(3000)]
    return page(text, 200, b"", b"<< /Font << %s >> >>" % named, more)


def contents():
    """A packed table of contents of 250 million entries."""
    many = 250 << 20
    head = b"%PDF-1.5\n1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n"
    how = b"/Type /XRef /Size %d /W [0 1 0] /Index [0 %d] /Root 1 0 R" % (many, many)
    return head + b"3 0 obj\n%s\nendobj\nstartxref\n%d\n%%%%EOF\n" % (stream(b"\0" * many, how), len(head))


def objects():
    """300 parts of the file that others are packed in, each of 4 MB."""
    inner = b"".join(b"%d %d " % (i + 1000, i * 2) for i in range(20))
    one = stream(inner + b"0 " * (2 * M), b"/Type /ObjStm /N 20 /First %d" % len(inner))
    whole = page(PLAIN, more=[one] * 300)
    return whole.replace(b"startxref", b"nothing")  # so that every one of them is opened


def eighty_fives():
    """240 MB of the letter that stands for four zeros."""
    return page(stream(b"z" * (240 << 20), b"", b"[/FlateDecode /ASCII85Decode]"))


def runs():
    """120 MB of the two bytes that stand for 128 of a kind."""
    return page(stream(b"\x81 " * (60 << 20), b"", b"[/FlateDecode /RunLengthDecode]"))


def photo():
    """A JPEG that says it has 36,000 x 36,000 dots, drawn in steps, and has the data of none."""
    size = b"\x8c\xa0\x8c\xa0"
    frame = b"\xff\xc2\x00\x14\x08%s\x04" % size + b"".join(b"%c\x11\x00" % (i + 1) for i in range(4))
    picture = b"/Type /XObject /Subtype /Image /Width 36000 /Height 36000 /BitsPerComponent 8 /ColorSpace /DeviceCMYK"
    data = b"\xff\xd8" + frame + b"\0" * (18 << 20)
    drawing = b"300 0 0 200 0 0 cm /I Do"
    return page(drawing, 200, b"", b"<< /XObject << /I 5 0 R >> >>", [stream(data, picture, b"/DCTDecode", packed=False)])


def rc4(key, data):
    row, out, j = list(range(256)), bytearray(), 0
    for i in range(256):
        j = (j + row[i] + key[i % len(key)]) & 255
        row[i], row[j] = row[j], row[i]
    j = 0
    for i, one in enumerate(data, 1):
        j = (j + row[i]) & 255
        row[i], row[j] = row[j], row[i]
        out.append(one ^ row[(row[i] + row[j]) & 255])
    return bytes(out)


def locked():
    """15 million texts of one letter in a file with a lock, which each of them is opened from by itself."""
    empty = bytes.fromhex("28bf4e5e4e758a4164004e56fffa01082e2e00b6d0683e802f0ca9fe6453697a")
    key = hashlib.md5(empty + bytes(32) + struct.pack("<i", -4)).digest()[:5]
    lock = b"<< /Filter /Standard /V 1 /R 2 /P -4 /O <%s> /U <%s> >>" % (b"00" * 32, rc4(key, empty).hex().encode())
    whole = page(PLAIN, more=[b"[%s]" % (b"(a)" * (15 * M))])
    return whole.replace(b"/Root 1 0 R >>", b"/Root 1 0 R /Info 5 0 R /Encrypt %s >>" % lock)


def form(drawing, more=b""):
    """A drawing of its own, as large as the page."""
    return stream(drawing, b"/Type /XObject /Subtype /Form /BBox [0 0 300 200] " + more)


def inks():
    """150,000 things as large as the page, each of which darkens what lies under it."""
    drawing = b".8 .8 .8 0 k 0 0 300 200 re f /D gs " + b"0 0 0 .01 k 0 0 300 200 re f " * 150000
    return page(drawing, resources=b"<< /ExtGState << /D << /BM /Multiply >> >> >>")


def masks():
    """2,000 things, each seen through a mask of its own that is 3,000 things."""
    drawing = b".8 .8 .8 0 k 0 0 300 200 re f " + b"".join(b"/M%d gs 0 0 0 .5 k 0 0 300 200 re f " % i for i in range(2000))
    one = b"/M%d << /BM /Multiply /SMask << /S /Luminosity /G 5 0 R >> >>"
    resources = b"<< /ExtGState << %s >> >>" % b" ".join(one % i for i in range(2000))
    light = b"".join(b"%d g %d 0 9 200 re f " % (i % 2, i % 300) for i in range(3000))
    return page(drawing, resources=resources, more=[form(light, b"/Group << /S /Transparency /CS /DeviceGray >>")])


def whites():
    """200 whites that overprint, over half a million things."""
    drawing = b"0 1 0 0 k " + b"".join(b"%d %d 40 40 re f " % (i % 260, i % 170) for i in range(M // 2))
    drawing += b"/W gs 0 0 0 0 k " + b"".join(b"%d %d 99 99 re f " % (i, i % 90) for i in range(200))
    return page(drawing, resources=b"<< /ExtGState << /W << /OP true /op true /OPM 1 >> >> >>")


def hairs():
    """300,000 shapes thinner than a hairline, one over the other."""
    return page(b"0 0 0 1 k " + b"".join(b"0 %d m 300 %d l 300 %d.1 l 0 %d.1 l f " % ((i % 190,) * 4) for i in range(300000)))


def letters():
    """Letters that are drawings, each of ten others: ten to the twentieth of them."""
    font = (
        b"<< /Type /Font /Subtype /Type3 /FontBBox [0 0 1 1] /FontMatrix [1 0 0 1 0 0] /FirstChar 97 /LastChar 97 /Widths [1] "
        b"/Encoding << /Differences [97 /a] >> /CharProcs << /a %d 0 R >> /Resources << /Font << /F %d 0 R >> >> >>"
    )
    fonts = [font % (25 + i, min(6 + i, 24)) for i in range(20)]
    text = b"BT /F 9 Tf (aaaaaaaaaa) Tj ET"
    drawn = [stream(b"1 0 d0 " + (text if i < 19 else b"0 0 1 1 re f")) for i in range(20)]
    return page(text, resources=b"<< /Font << /F 5 0 R >> >>", more=fonts + drawn)


def programs():
    """100,000 gradients whose colours a little program of 9,000 words works out anew in every place."""
    way = b"/FunctionType 4 /Domain [0 1] /Range [0 1 0 1 0 1 0 1]"
    colour = stream(b"{ " + b"dup sin pop " * 3000 + b"dup dup dup }", way)
    shade = b"<< /ShadingType 2 /ColorSpace /DeviceCMYK /Coords [0 0 300 0] /Function 5 0 R /Extend [true true] >>"
    return page(b"/S sh " * 100000, resources=b"<< /Shading << /S %s >> >>" % shade, more=[colour])


def mesh():
    """400,000 triangles that each cover the page, drawn a hundred times."""
    corners = b"".join(b"\0" + spot + b"\x20\x80\xc0" for spot in (b"\0\0\0\0", b"\xff\xff\0\0", b"\0\0\xff\xff"))
    how = b"/ShadingType 4 /ColorSpace /DeviceRGB /BitsPerCoordinate 16 /BitsPerComponent 8 /BitsPerFlag 8"
    data = stream(corners * 400000, how + b" /Decode [-300 900 -300 900 0 1 0 1 0 1]")
    return page(b"/S sh " * 100, resources=b"<< /Shading << /S 5 0 R >> >>", more=[data])


def tiles():
    """20,000 shapes filled with a pattern of 20,000 things."""
    how = b"/Type /Pattern /PatternType 1 /PaintType 1 /TilingType 1 /BBox [0 0 90 90] /XStep 90 /YStep 90 /Resources << >>"
    tile = stream(b"".join(b"%d %d 9 9 re f " % (i % 80, i % 77) for i in range(20000)), how)
    drawing = b"/Pattern cs /P scn " + b"0 0 300 200 re f " * 20000
    return page(drawing, resources=b"<< /Pattern << /P 5 0 R >> >>", more=[tile])


def forms():
    """Drawings one within the other, each of which has the next one ten times: ten to the twentieth of them."""
    apart = b"/Group << /S /Transparency /I true /K true >> /Resources << /XObject << /X %d 0 R >> >>"
    inner = [form(b"/X Do " * 10 if i < 19 else b"0 0 300 200 re f", apart % min(6 + i, 24)) for i in range(20)]
    return page(b"/X Do " * 10, resources=b"<< /XObject << /X 5 0 R >> >>", more=inner)


def dxf(*groups):
    return "\n".join(
        ["0", "SECTION", "2", "HEADER", "9", "$ACADVER", "1", "AC1015", "9", "$INSUNITS", "70", "4", "0", "ENDSEC", *groups, ""]
    )


def blocks():
    """Six blocks, each of which has the next one a million times, and the last one nothing that is cut."""
    said = ["0", "SECTION", "2", "BLOCKS"]
    many = ["70", "1000", "71", "1000", "44", "1", "45", "1"]
    for i in range(6):
        inner = ["0", "POINT", "8", "0"] if i == 5 else ["0", "INSERT", "2", f"B{i + 1}", *many]
        said += ["0", "BLOCK", "2", f"B{i}", *inner, "0", "ENDBLK"]
    said += ["0", "ENDSEC", "0", "SECTION", "2", "ENTITIES", "0", "INSERT", "2", "B0", "0", "ENDSEC", "0", "EOF"]
    return dxf(*said).encode()


def groups():
    """60 MB of the shortest things a DXF can name."""
    head = b"0\nSECTION\n2\nENTITIES\n"
    return head + b"0\nA\n" * (((60 << 20) - 200) // 4) + b"0\nENDSEC\n0\nEOF\n"


FILES = {
    **{name: (lambda draw=draw, high=14000 if name == "stripes" else 200: page(draw(), high)) for name, draw in DRAWINGS.items()},
    "layers": layers,
    "switches": switches,
    "fonts": fonts,
    "contents": contents,
    "trailers": lambda: b"%PDF-1.4\n" + b"trailer(" * (600 * 1000),
    "beginnings": lambda: b"%PDF-1.4\n" + b"1 0 obj " * (700 * 1000),
    "nothing but zeros": lambda: b"%PDF-1.4\n" + b"\0" * (300 << 20),
    "objects": objects,
    "eighty fives": eighty_fives,
    "runs": runs,
    "photo": photo,
    "locked": locked,
    "inks": inks,
    "masks": masks,
    "whites": whites,
    "hairs": hairs,
    "letters": letters,
    "programs": programs,
    "mesh": mesh,
    "tiles": tiles,
    "forms": forms,
    "dxf blocks": blocks,
    "dxf groups": groups,
}


def one(name):
    kind = "dxf" if name.startswith("dxf") else "pdf"
    path = WORK / f"harm_{name.replace(' ', '_')}.{kind}"
    path.write_bytes(FILES[name]())
    plain = WORK / f"plain_{name.replace(' ', '_')}.pdf"
    plain.write_bytes(page(PLAIN))
    with Server(CORELDRAW_MCP_TIMEOUT=str(SECONDS)) as server:
        process, peak, over = psutil.Process(server.pid), 0, threading.Event()

        def watch():
            nonlocal peak
            while not over.wait(0.02):
                peak = max(peak, process.memory_info().private)
                if peak > 6e9:  # before it takes all of the PC's
                    process.kill()

        watching = threading.Thread(target=watch, daemon=True)
        watching.start()
        began = time.time()
        answer = server.call(f"check_{kind}", path=str(path))
        took = time.time() - began
        after = server.call("check_pdf", path=str(plain))
        for _ in range(20):  # the memory goes back to the PC a moment later
            time.sleep(0.25)
            left = process.memory_info().private
            if left >> 20 < LEFT_MB / 3:
                break
        # The same again, taken back: nobody waits for its answer, and the next call is answered.
        back = 0
        if took > 4:
            server.send("tools/call", {"name": f"check_{kind}", "arguments": {"path": str(path)}})
            time.sleep(2)
            server.take_back()
            began = time.time()
            after = (
                after if server.call("check_pdf", path=str(plain)) == after else {"after one was taken back": "another answer"}
            )
            back = time.time() - began
        over.set()
        watching.join()
        said = answer.get("refused") or f"looked through: {len(answer.get('problems', []))} problems"
        said = said.split("can't be read as a " + kind.upper() + ": ")[-1]
        told = {"kb": round(path.stat().st_size / 1024), "seconds": round(took, 1), "most_mb": peak >> 20, "left_mb": left >> 20}
        if back:
            told["taken_back_s"] = round(back, 1)
        bad = took > SECONDS + OVER or back > OVER or peak >> 20 > MOST_MB or left >> 20 > LEFT_MB
        wrong = [f"{name}: {told}, {said}"] if bad else []
        wrong += [] if after.get("clean") else [f"{name}: a plain file afterwards: {after}"]
        print(json.dumps({"name": name, **told, "said": said, "wrong": wrong, "version": server.version}))
    path.unlink()


def main():
    began = time.time()
    WORK.mkdir(exist_ok=True)
    if len(sys.argv) > 1:
        one(sys.argv[1])
        return
    parts = side_by_side([[name] for name in FILES], at_once=4)
    receipt(
        "harm",
        [each for part in parts for each in part.pop("wrong")],
        began,
        what="small files that say very much: how long check_pdf and check_dxf look at each, how much memory that takes, "
        "and how soon the next call is answered when one is taken back",
        version={part.pop("version") for part in parts}.pop(),
        longest_call_s=SECONDS,
        files={part.pop("name"): part for part in parts},
    )


main()
