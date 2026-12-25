# /// script
# requires-python = ">=3.12"
# dependencies = ["fonttools"]
# ///
"""
What list_fonts says of the fonts on this PC, which it asks Windows, against the letter tables in the font files.

    uv run checks/fonts.py

Fonts of signs have no letters to compare, and the thinner and wider ones of a font that has all of them in one file no name there.
"""

import os
import pathlib
import time
import winreg

from common import Server, receipt
from fontTools.ttLib import TTCollection, TTFont, TTLibError

KEY = r"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Fonts"
TEXTS = {
    "armenian": "".join(map(chr, [*range(0x531, 0x557), *range(0x561, 0x588)])),
    "cyrillic": "".join(map(chr, range(0x410, 0x450))),
    "western": "ÄÖÜäöüßÀÉÈÊÇàéèêç€№",
}


def files():
    """Every font file Windows has a name for, a PC's and a person's own."""
    windows = pathlib.Path(os.environ["WINDIR"]) / "Fonts"
    for root in (winreg.HKEY_LOCAL_MACHINE, winreg.HKEY_CURRENT_USER):
        try:
            key = winreg.OpenKey(root, KEY)
        except OSError:
            continue
        with key:
            for i in range(winreg.QueryInfoKey(key)[1]):
                yield windows / winreg.EnumValue(key, i)[1]


def faces():
    """Of each family the letters of its plainest face, the one a program gets that asks for no other; and what can't be read."""
    plainest, broken = {}, []
    for path in {path for path in files() if path.suffix.lower() in (".ttf", ".otf", ".ttc") and path.exists()}:
        for font in TTCollection(path).fonts if path.suffix.lower() == ".ttc" else [TTFont(path, lazy=True)]:
            try:
                table = font["cmap"].getBestCmap()
            except TTLibError:  # its table ends too soon, and Windows reads it all the same
                broken.append(path.name)
                continue
            if table is None:  # signs under numbers of their own, not letters
                continue
            looks = font["OS/2"]
            rank = (bool(looks.fsSelection & 1), abs(looks.usWeightClass - 400), abs(looks.usWidthClass - 5))
            for record in font["name"].names:
                if record.nameID == 1 and record.platformID == 3:
                    family = record.toUnicode().lower()
                    if family not in plainest or rank < plainest[family][0]:
                        plainest[family] = (rank, table.keys())
    return {family: letters for family, (_, letters) in plainest.items()}, sorted(broken)


def main():
    began = time.time()
    (known, broken), wrong, have = faces(), [], {}
    with Server() as server:
        asked = time.time()
        fonts = server.call("list_fonts")["fonts"]
        took = time.time() - asked
        both = [name for name in fonts if name.lower() in known]
        for language, text in TEXTS.items():
            said = set(server.call("list_fonts", text=text)["fonts"])
            have[language] = len(said)
            for name in both:
                lacks = [letter for letter in text if ord(letter) not in known[name.lower()]]
                if bool(lacks) == (name in said):
                    wrong.append(f"{name}: {language}, its file lacks {''.join(lacks) or 'nothing'}")
        version = server.version
    receipt(
        "fonts",
        wrong,
        began,
        what="what list_fonts says of the fonts on this PC, against the letter tables in the font files",
        version=version,
        fonts=len(fonts),
        held_to_their_files=len(both),
        not_read=broken,
        with_every_letter=have,
        list_seconds=round(took, 2),
    )


main()
