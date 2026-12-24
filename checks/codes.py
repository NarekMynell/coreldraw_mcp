# /// script
# requires-python = ">=3.12"
# dependencies = ["numpy", "python-barcode", "qrcode", "zxing-cpp"]
# ///
"""
The QR codes and barcodes of create_barcode, against other programs: zxing reads each off the outlines the server draws, and
the squares are held to python-qrcode's and python-barcode's.

    uv run checks/codes.py               the codes the receipt counts
    uv run checks/codes.py 7 100         a hundred random ones of each kind, by a seed

CorelDRAW has no part in it: the outlines are asked of the server's own code, before they are drawn.
"""

import base64
import json
import random
import string
import subprocess
import sys
import time
from importlib.metadata import version as version_of

import barcode
import numpy as np
import qrcode
import zxingcpp
from common import EXE, WORK, receipt, side_by_side
from qrcode import constants
from qrcode.util import QRData

PARTS = [
    ("versions", 0, 4),
    ("versions", 1, 4),
    ("versions", 2, 4),
    ("versions", 3, 4),
    *(("random", seed, 250) for seed in range(1, 5)),
]
CAPITALS = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ $%*+-./:"
ARMENIAN = "".join(map(chr, [*range(0x531, 0x557), *range(0x561, 0x588)]))
ASCII = "".join(map(chr, range(32, 127)))
READS = {"qr": "QRCode", "ean13": "EAN13", "ean8": "EAN8", "code128": "Code128"}
LEVELS = {level: getattr(constants, f"ERROR_CORRECT_{level}") for level in "LMQH"}

ASK = r"""
param($exe, $from, $to)
Add-Type -TypeDefinition @'
using System; using System.Collections; using System.IO; using System.Linq; using System.Reflection; using System.Text;
public static class Ask {
  public static void All(string exe, string from, string to) {
    var any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    var type = Assembly.LoadFrom(exe).GetType("CorelMcp.Host.Barcode", true);
    MethodInfo of = type.GetMethod("Of", any), outlines = type.GetMethod("Outlines", any);
    FieldInfo dark = type.GetField("Dark", any), text = type.GetField("Text", any), level = type.GetField("Correction", any);
    using (var said = new StreamWriter(to))
      foreach (var line in File.ReadLines(from)) {
        var asked = line.Split(' ');
        var code = of.Invoke(null, new object[] { Encoding.UTF8.GetString(Convert.FromBase64String(asked[2])), asked[0], asked[1] == "-" ? null : asked[1] });
        said.Write(level.GetValue(code) + "|" + Convert.ToBase64String(Encoding.UTF8.GetBytes((string)text.GetValue(code))) + "|" + code.ToString().Replace("\n", "/") + "|");
        said.WriteLine(string.Join(";", ((IEnumerable)outlines.Invoke(null, new[] { dark.GetValue(code) })).Cast<IEnumerable>().Select(one =>
          string.Join(" ", one.Cast<ValueTuple<int, int>>().Select(corner => corner.Item1 + "," + corner.Item2)))));
      }
  }
}
'@
[Ask]::All($exe, $from, $to)
"""


def drawn(asked, name):
    """What the server draws for each of (kind, correction, text): its correction, its text, its squares and its outlines."""
    WORK.mkdir(parents=True, exist_ok=True)
    script, before, after = (WORK / f"codes-{name}.{end}" for end in ("ps1", "txt", "out"))
    script.write_text(ASK, encoding="utf-8")
    lines = (f"{kind} {level or '-'} {base64.b64encode(text.encode()).decode()}\n" for kind, level, text in asked)
    before.write_text("".join(lines), encoding="ascii")
    powershell = ["powershell", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", script, EXE, before, after]
    subprocess.run(powershell, check=True, stdout=subprocess.DEVNULL)
    for line in after.read_text(encoding="ascii").splitlines():
        level, text, squares, outlines = line.split("|")
        rows = np.array([[int(one) for one in row] for row in squares.split("/")])
        corners = [[tuple(map(int, corner.split(","))) for corner in one.split()] for one in outlines.split(";")]
        yield level, base64.b64decode(text).decode(), rows, corners


def filled(outlines, high, wide):
    """What the outlines hold by either rule of filling, and whether two of them run along each other."""
    crossed, wound, edges = np.zeros((high, wide), int), np.zeros((high, wide), int), set()
    twice = False
    for corners in outlines:
        for (x0, y0), (x1, y1) in zip(corners, corners[1:] + corners[:1], strict=True):
            if (x0 == x1) == (y0 == y1):
                raise ValueError(f"a side aslant: {x0},{y0} to {x1},{y1}")
            low, up = min(y0, y1), max(y0, y1)
            crossed[low:up, x0:] += x0 == x1
            wound[low:up, x0:] += (1 if y1 < y0 else -1) * (x0 == x1)
            along = [("y", x0, y) for y in range(low, up)] or [("x", x, y0) for x in range(min(x0, x1), max(x0, x1))]
            twice |= not edges.isdisjoint(along)
            edges.update(along)
    return crossed % 2, wound, twice


def picture(rows, kind):
    """The code as a scanner sees it: black on white, the light round it no wider than the tool says it needs."""
    quiet = {"qr": 4, "ean13": 11, "ean8": 7, "code128": 10}[kind]
    if kind == "qr":
        rows = np.pad(rows, quiet)
    else:
        rows = np.pad(np.vstack([np.repeat(rows[:1], 40, 0), np.repeat(rows[-1:], 5, 0)]), ((4, 4), (quiet, quiet)))
    return np.repeat(np.repeat(255 - 255 * rows.astype(np.uint8), 3, 0), 3, 1)


def read(rows, kind):
    return [one.text for one in zxingcpp.read_barcodes(picture(rows, kind), formats=getattr(zxingcpp.BarcodeFormat, READS[kind]))]


def qr(text, level, **more):
    code = qrcode.QRCode(error_correction=LEVELS[level], border=0, **more)
    code.add_data(QRData(text.encode()), optimize=0)
    return code


def fault(asked, code):
    """What is wrong with one, or None."""
    (kind, level, text), (corrects, says, rows, outlines) = asked, code
    even, wound, twice = filled(outlines, *rows.shape)
    if twice or (even != rows).any() or (wound != rows).any():
        return "its outlines aren't its squares"
    whole = {"ean13": 13, "ean8": 8}.get(kind)
    if whole and (len(says) != whole or not says.startswith(text)) or not whole and says != text:
        return f"it says {says}"
    if read(rows, kind) != [says]:
        return f"read as {read(rows, kind)}"
    if kind == "qr":
        if "LMQH".index(corrects) < "LMQH".index(level):
            return f"corrects {corrects}"
        version, smallest = (len(rows) - 17) // 4, qr(text, level).best_fit()
        if version != smallest:
            return f"version {version}, not {smallest}"
        mask = int("".join(map(str, rows[8, 2:5])), 2) ^ 0b101  # it is written there
        theirs = qr(text, corrects, version=version, mask_pattern=mask)
        theirs.make(fit=False)
        return "not python-qrcode's squares" if (np.array(theirs.modules, dtype=int) != rows).any() else None
    maker = {"ean13": barcode.EAN13, "ean8": barcode.EAN8, "code128": barcode.Code128}[kind]
    theirs = maker(text).build()[0].replace("G", "1")
    if kind == "code128":  # theirs of a text that begins with 99 is short of a sign, and isn't read
        fewer = len(theirs) < rows.shape[1] and read(np.array([[*map(int, theirs)]]), kind) == [says]
        return f"{rows.shape[1]} wide, and {len(theirs)} is enough" if fewer else None
    return None if "".join(map(str, rows[0])) == theirs else "not python-barcode's bars"


def fits(version, level, letter):
    """How many of a letter a version holds."""
    low, high = 1, 7100
    while low < high:
        middle = (low + high + 1) // 2
        try:
            fine = qr(letter * middle, level).best_fit() <= version
        except qrcode.exceptions.DataOverflowError:
            fine = False
        low, high = (middle, high) if fine else (low, middle - 1)
    return low


def part(kind, seed, many):
    rnd = random.Random(f"{kind} {seed}")

    def words(letters, low, high):
        return "".join(rnd.choice(letters) for _ in range(rnd.randint(low, high)))

    asked = []
    if kind == "versions":
        for version in range(1 + int(seed), 41, int(many)):
            for level in "LMQH":
                letters = rnd.choice([string.digits, CAPITALS[10:36], string.ascii_lowercase])
                long = fits(version, level, letters[0])
                asked.append(("qr", level, words(letters, long, long)))
    else:
        for _ in range(int(many)):
            site = f"https://{words(string.ascii_lowercase, 3, 14)}.am/{words(string.ascii_letters + string.digits + '-_/?=&', 0, 40)}"
            texts = [
                site,
                *(words(*one) for one in ((ARMENIAN + " ,.", 1, 60), (string.digits, 1, 40), (CAPITALS, 1, 40), (ASCII, 1, 90))),
            ]
            serial = words(string.ascii_uppercase, 0, 4) + words("-/ ", 0, 1) + words(string.digits, 1, 12) + words(ASCII, 0, 2)
            asked.append(("qr", rnd.choice("LMQH"), rnd.choice(texts)))
            asked.append(("ean13", None, words(string.digits, 12, 12)))
            asked.append(("ean8", None, words(string.digits, 7, 7)))
            asked.append(("code128", None, rnd.choice([serial, words(ASCII, 1, 20), words(string.digits + "a", 1, 20)])))
        asked = [one for one in asked if one[2].strip() == one[2]]
    wrong = {}
    for one, code in zip(asked, drawn(asked, f"{kind}{seed}"), strict=True):
        why = fault(one, code)
        if why:
            wrong.setdefault(why.split(" ")[0], []).append([*one, why])
    counted = {name: sum(one[0] == name for one in asked) for name in READS}
    print(json.dumps({"counted": counted, "wrong": [one for all_of_it in wrong.values() for one in all_of_it[:3]]}))


def main():
    if len(sys.argv) == 4:
        return part(*sys.argv[1:])
    began = time.time()
    parts = [("random", *sys.argv[1:])] if len(sys.argv) == 3 else PARTS
    said = side_by_side(parts, 4)
    counted = {name: sum(one["counted"][name] for one in said) for name in READS}
    held_to = {name: version_of(name) for name in ("zxing-cpp", "qrcode", "python-barcode")}
    receipt("codes", [one for part_of_it in said for one in part_of_it["wrong"]], began, held_to=held_to, codes=counted)


if __name__ == "__main__":
    main()
