# /// script
# requires-python = ">=3.12"
# dependencies = ["ezdxf", "pillow", "pypdfium2"]
# ///
"""
Works in a real CorelDRAW. First every call of ToolCalls.txt, each in a drawing of its own: what the tests' stand-in takes has to
be taken there too, and what it refuses refused. Then what only CorelDRAW itself can answer: whether what it exports, saves and
cuts out is what was drawn, and what it does where its help says nothing.

    uv run checks/live.py                all of it
    uv run checks/live.py pdf dxf        only these of its parts

It starts a CorelDRAW of its own that nobody sees, and never the one on the screen: it closes every drawing there is without
a question. It ends with 2 where CorelDRAW needs a person first: a sign-in, a question as it starts. All it was told lies in
checks/work/live/said.txt with the files it made, and docs/proofs/live.json has what came of it.
"""

import json
import re
import sys
import time
import zlib

import ezdxf
import ezdxf.bbox
import pypdfium2
from common import ROOT, WORK, Server, receipt
from PIL import Image

HERE = WORK / "live"
MM = 25.4 / 72

CLOSE = (
    "foreach (Document d in app.Documents.Cast<Document>().ToArray()) { d.Dirty = false; d.Close(); } return app.Documents.Count;"
)
# The drawing of ToolCalls.txt.
SCENE = """
var d = app.CreateDocument(); d.Unit = cdrMillimeter; d.ReferencePoint = cdrBottomLeft;
var p = d.ActivePage; p.SetSize(210, 297);
var one = p.ActiveLayer; one.Name = "Layer 1";
var cut = p.CreateLayer("Cut"); var slot = cut.CreateRectangle2(0, 0, 5, 40); slot.ConvertToCurves(); slot.Name = "slot";
one.Activate();
var plate = one.CreateRectangle2(10, 20, 100, 50); plate.Name = "plate"; plate.Outline.SetProperties(0.5);
plate.Fill.ApplyUniformFill(app.CreateCMYKColor(0, 50, 100, 0));
var hole = one.CreateEllipse(30, 50, 40, 30); hole.Name = "hole";
hole.Fill.ApplyFountainFill(app.CreateCMYKColor(0, 0, 0, 100), app.CreateCMYKColor(0, 0, 0, 0));
one.CreateArtisticText(10, 80, "Steel, steel", Font: "Arial", Size: 24).Name = "title";
var mark = one.CreateRectangle2(120, 20, 30, 30); mark.ConvertToCurves(); mark.Name = "mark";
var both = app.CreateShapeRange(); both.Add(mark); both.Add(one.CreateRectangle2(155, 20, 10, 10)); both.Group().Name = "logo";
p.GuidesLayer.CreateGuideAngle(0, 50, 0); p.GuidesLayer.CreateGuideAngle(40, 0, 90);
d.AddPages(1); var back = d.Pages[2]; back.Name = "Back"; back.SetSize(90, 50);
back.ActiveLayer.CreateParagraphText(5, 45, 85, 5, "Cut from steel", Font: "Arial", Size: 12).Name = "note";
d.Pages[1].Activate(); d.Pages[1].Layers["Layer 1"].Activate(); hole.CreateSelection();
return d.ActivePage.Shapes.Count;
"""
# A card with its ground 3 mm past each side.
CARD = """
page.SetSize(90, 50);
Shape Filled(Shape s, string name, Color c) { s.Fill.ApplyUniformFill(c); s.Outline.SetNoOutline(); s.Name = name; return s; }
Filled(layer.CreateRectangle2(-3, -3, 96, 56), "ground", app.CreateCMYKColor(0, 60, 100, 0));
Filled(layer.CreateEllipse2(70, 25, 10, 10), "dot", app.CreateCMYKColor(100, 0, 0, 0));
Filled(layer.CreateArtisticText(10, 20, "Խանութ 24", Font: "Arial", Size: 24), "word", app.CreateCMYKColor(0, 0, 0, 100));
return page.Shapes.Count;
"""


class Live:
    """CorelDRAW through the server, and what came of it."""

    def __init__(self, server, words):
        self.server, self.words = server, words
        self.part, self.wrong, self.facts, self.calls = "", [], {}, 0

    def say(self, what):
        self.words.write(f"[{self.part}] {what if isinstance(what, str) else json.dumps(what, ensure_ascii=False)}\n")
        self.words.flush()

    def tool(self, name, /, **asked):
        """A tool's answer; {"refused": why}."""
        began = time.time()
        said = self.server.call(name, **asked)
        self.calls += 1
        self.say(
            {
                name: {k: v if len(str(v)) < 300 else "..." for k, v in asked.items()},
                "s": round(time.time() - began, 2),
                "=": said,
            }
        )
        return said

    def code(self, text):
        said = self.tool("run_code", code=text)
        return said.get("result", said)

    def fresh(self, width=210, height=297):
        self.code(CLOSE)
        self.code(f"var d = app.CreateDocument(); d.Unit = cdrMillimeter; d.ActivePage.SetSize({width}, {height}); return 0;")

    def fact(self, name, what):
        """What nobody could say before."""
        self.facts.setdefault(self.part, {})[name] = what

    def expect(self, name, got, *wanted):
        """What has to be so: one of these."""
        if got not in wanted:
            self.wrong.append(f"{self.part}: {name}: {str(got)[:400]}, not {' or '.join(map(str, wanted))}")

    def done(self, name, said):
        """What has to work."""
        if "refused" in said:
            self.wrong.append(f"{self.part}: {name}: {said['refused'][:400]}")
        return said

    def clean(self, name, said):
        """A file that has to be made, and to be read back as it was asked for."""
        if not self.done(name, said).get("check", {}).get("clean", True):
            self.wrong.append(f"{self.part}: {name}: {str(said['check'].get('problems'))[:400]}")
        return said


def tools(live):
    lines = (ROOT / "src/CorelMcpHost.Tests/ToolCalls.txt").read_text("utf-8").splitlines()
    for at, line in enumerate(lines):
        if not line or line[0] in " #":
            continue
        end = next((i for i in range(at + 1, len(lines)) if not lines[i].startswith("  ")), len(lines))
        is_taken = lines[end - 1].startswith("  = ")
        tool, _, asked = line.partition(" ")
        live.code(CLOSE)
        live.code(SCENE)
        said = live.tool(tool, **json.loads(asked or "{}"))
        if is_taken == ("refused" in said):
            live.wrong.append(f"tools: {line[:300]}: {said.get('refused', 'taken')[:300]}")
    live.code(CLOSE)


def drawn(path):
    """Where each thing on the first page of a PDF begins, mm from the left, and the page's boxes as the file has them."""
    document = pypdfium2.PdfDocument(path)
    page = document[0]
    lefts = sorted({round(one.get_bounds()[0] * MM) for one in page.get_objects()})
    raw = path.read_bytes()
    boxes = sorted({one.decode() for one in re.findall(rb"/(BleedBox|TrimBox|ArtBox|CropBox|OutputIntents)\b", raw)})
    document.close()
    return lefts, boxes


def pdf(live):
    live.fresh()
    live.code(CARD)
    ways = [
        *({}, {"bleed": 3}, {"bleed": 3, "cropMarks": True}, {"colors": "cmyk"}, {"colors": "cmyk", "bleed": 3}),
        *({"colors": "cmyk", "bleed": 3, "cropMarks": True}, {"colors": "rgb", "bleed": 3}, {"colors": "gray", "bleed": 3}),
        *({"standard": one, "bleed": 3} for one in ("x1a", "x3", "x4")),
        *({"standard": "x4", "bleed": 3, "cropMarks": True}, {"textAsCurves": True, "bleed": 3}),
    ]
    for i, way in enumerate(ways):
        path = HERE / f"card{i}.pdf"
        said = live.clean(f"a PDF with {way}", live.tool("export_pdf", path=str(path), **way))
        if path.exists():
            live.expect(f"its size with {way}", said["check"]["sizeMm"], "90 x 50")
            live.fact(f"boxes with {way}", drawn(path)[1])
    live.code('page.FindShape("dot").CreateSelection(); return 0;')
    live.done("a PDF of the selection", live.tool("export_pdf", path=str(HERE / "chosen.pdf"), range="selection"))
    live.expect(
        "what stays selected", live.code("return doc.SelectionRange.Cast<Shape>().Select(s => s.Name).ToArray();"), ["dot"]
    )


def unpacked(path):
    """All of a PDF's words, those in its packed streams too."""
    raw = path.read_bytes()
    words = [raw]
    for one in re.finditer(rb"stream\r?\n", raw):
        try:
            words.append(zlib.decompressobj().decompress(raw[one.end() :], 4_000_000))
        except zlib.error:
            continue
    return b"\n".join(words)


def inks(live):
    live.fresh()
    live.code(CARD)
    live.code("""
layer.CreateRectangle2(5, 5, 10, 10).Fill.ApplyUniformFill(Spot("PANTONE 286 C"));
layer.CreateRectangle2(20, 5, 10, 10).Outline.SetProperties(0.0762, Color: Spot("CutContour"));
layer.CreateRectangle2(35, 5, 10, 10).Fill.ApplyUniformFill(Spot("Dieline", "0,100,0,0"));
return page.Shapes.Count;""")
    names = {"PANTONE 286 C", "CutContour", "Dieline"}
    for way, has in (
        ({}, names),
        ({"colors": "cmyk"}, names),
        ({"standard": "x4"}, names),
        ({"colors": "cmyk", "spotColors": False}, set()),
    ):
        said = live.clean(f"inks with {way}", live.tool("export_pdf", path=str(HERE / "inks.pdf"), bleed=3, **way))
        live.expect(f"inks of their own with {way}", names & set(said.get("check", {}).get("colors", {})), has)
    live.fresh()
    live.code(CARD)
    live.code("""
page.FindShape("dot").OverprintFill = true; var w = layer.CreateRectangle2(12, 30, 8, 8);
w.Fill.ApplyUniformFill(app.CreateCMYKColor(0, 0, 0, 0)); w.Outline.SetNoOutline(); w.OverprintFill = true; return 0;""")
    path = HERE / "over.pdf"
    said = live.tool("export_pdf", path=str(path), bleed=3, colors="cmyk")
    live.expect("a white that overprints is told", "overprint" in str(said), True)
    if path.exists():
        live.fact(
            "how overprint is written", sorted({one.decode() for one in re.findall(rb"/(?:OP|op|OPM) ?\w+", unpacked(path))})
        )


def effects(live):
    live.fresh()
    live.code(CARD)
    for name, tool, asked in (
        ("a shadow", "drop_shadow", {"name": "word"}),
        ("a gradient", "set_fill_gradient", {"name": "dot", "from": "#ffffff", "to": "#003366"}),
        ("half seen through", "set_transparency", {"name": "dot", "percent": 40}),
        ("a contour", "contour_shape", {"name": "dot", "offset": 2, "steps": 2}),
    ):
        live.done(name, live.tool(tool, **asked))
        said = live.clean(f"a PDF with {name}", live.tool("export_pdf", path=str(HERE / "effect.pdf"), bleed=3, colors="cmyk"))
        live.fact(name, said.get("check", {}).get("notes", []))
    live.done("a picture of the page", live.tool("preview", range="page"))


def layers(live):
    live.fresh(100, 100)
    live.code("""
Layer New(string name, double x) { var l = page.CreateLayer(name); l.CreateRectangle2(x, 10, 20, 20); return l; }
New("Հատում", 10); New("Hidden", 40).Visible = false; New("Not printed", 70).Printable = false;
page.DesktopLayer.CreateRectangle2(150, 10, 20, 20); return 0;""")
    live.done("a PDF of layers", live.tool("export_pdf", path=str(HERE / "layers.pdf")))
    live.expect("what of the layers is in the PDF", drawn(HERE / "layers.pdf")[0], [10, 40])
    live.done("a DXF of layers", live.tool("export_dxf", path=str(HERE / "layers.dxf"), range="page"))
    live.expect("what of the layers is in the DXF", cut(HERE / "layers.dxf")["lefts"], [10, 40])
    live.fact("layers in the DXF", cut(HERE / "layers.dxf")["layers"])
    live.code('doc.MasterPage.CreateLayer("Everywhere").CreateRectangle2(5, 80, 10, 10); return 0;')
    live.done("a PDF with a master page", live.tool("export_pdf", path=str(HERE / "master.pdf")))
    live.expect("what of the master page is in the PDF", drawn(HERE / "master.pdf")[0], [5, 10, 40])


def cut(path):
    """What a cutting table finds in a DXF."""
    document = ezdxf.readfile(path)
    model = document.modelspace()
    box = ezdxf.bbox.extents(model)
    return {
        "unit": document.header.get("$INSUNITS"),
        "kinds": sorted({one.dxftype() for one in model}),
        "layers": sorted({one.dxf.layer for one in model}),
        "lefts": sorted({round(ezdxf.bbox.extents([one]).extmin.x) for one in model}),
        "box": [round(one, 2) for one in (box.extmin.x, box.extmin.y, box.extmax.x, box.extmax.y)],
    }


def dxf(live):
    live.fresh(200, 200)
    live.code("""
layer.CreateRectangle2(10, 10, 100, 60).Fill.ApplyUniformFill(app.CreateRGBColor(0, 0, 0)); layer.CreateEllipse2(40, 40, 10, 10);
layer.CreateEllipse2(80, 40, 15, 8); layer.CreateRectangle(130, 60, 180, 10, 20, 20, 20, 20);
layer.CreateArtisticText(10, 170, "ԱԲ", Font: "Arial", Size: 60); return page.Shapes.Count;""")
    for version in ("14", "2000", "2007", "2018"):
        path = HERE / f"plate{version}.dxf"
        said = live.clean(f"a DXF of version {version}", live.tool("export_dxf", path=str(path), version=version))
        if path.exists():
            found = cut(path)
            live.expect(
                f"where a DXF of {version} begins and how far right it goes",
                [*found["box"][:2], found["box"][2]],
                [10.0, 10.0, 180.0],
            )
            live.fact(f"what a DXF of {version} is made of", [found["kinds"], found["unit"]])
            live.fact("a filled square in it", said.get("check", {}).get("notes", []))
    live.fresh(100, 100)
    began = time.time()
    live.done("a QR code", live.tool("create_barcode", text="https://example.com/p/2026-0148", x=10, y=10, width=40))
    live.fact("a QR code, s", round(time.time() - began, 2))
    live.expect("one closed curve", live.code("return page.Shapes.Count == 1 && page.Shapes[1].Curve.Closed;"), True)
    live.done("a DXF of a QR code", live.tool("export_dxf", path=str(HERE / "code.dxf")))


def changed(live):
    """What CorelDRAW counts as a change: to look or to export is none."""
    live.fresh()
    live.code(CARD)
    path = HERE / "saved.cdr"
    live.done("a save", live.tool("save_document_as", path=str(path)))
    look = "return doc.Dirty;"
    live.expect("changed once saved", live.code(look), False)
    for name, tool, asked in (
        ("a picture", "preview", {"range": "page"}),
        ("a list", "list_shapes", {}),
        ("a picture of one shape", "export_png", {"path": str(HERE / "word.png"), "name": "word", "dpi": 150}),
        ("a PDF", "export_pdf", {"path": str(HERE / "saved.pdf"), "bleed": 3, "colors": "cmyk"}),
        ("a DXF", "export_dxf", {"path": str(HERE / "saved.dxf")}),
        ("code that does nothing", "run_code", {"code": "return 1;"}),
    ):
        live.done(name, live.tool(tool, **asked))
        live.expect(f"changed by {name}", live.code(look), False)
    for version in (17, 21):
        old = HERE / f"old{version}.cdr"
        live.done(f"a copy for {version}", live.tool("save_document_as", path=str(old), version=version))
        live.code(CLOSE)
        live.done(f"one of {version} opened", live.tool("open_document", path=str(old)))
        live.fact(f"changed as one of {version} is opened", live.code(look))
        live.code('page.FindShape("dot").Move(1, 0); return 0;')
        live.done(f"one of {version} saved", live.tool("save_document"))
        live.expect(f"changed once one of {version} is saved", live.code(look), False)
    live.fresh()
    live.code('doc.BeginCommandGroup("x"); layer.CreateRectangle2(1, 1, 1, 1); doc.EndCommandGroup(); return 0;')
    live.done("a step back", live.tool("undo"))
    live.expect("shapes after a step back", live.code("return page.Shapes.Count;"), 0)


def order(live):
    live.fresh()
    live.code("for (int i = 1; i <= 6; i++) layer.CreateRectangle2(i * 12, 10, 10, 10).Name = i.ToString(); return 0;")
    names = 'return string.Join("", page.Shapes.Cast<Shape>().Select(s => s.Name));'
    live.expect("the order things are in", live.code(names), "654321")
    for asked, wanted in (
        ({"indices": [2, 4], "position": "front"}, "536421"),
        ({"indices": [2, 4], "position": "back"}, "562134"),
    ):
        live.done(f"{asked}", live.tool("order_shape", **asked))
        live.expect(f"the order after {asked}", live.code(names), wanted)
    live.done("copies", live.tool("duplicate_shape", indices=[1, 3], offsetX=0, offsetY=20))
    live.fact("the order after copies of the first and the third", live.code(names))


def units(live):
    live.fresh()
    said = live.code("""
var r = layer.CreateRectangle2(10, 10, 50, 30); r.Outline.SetProperties(0.5); var was = r.Outline.Width; r.Outline.Width = 0.25;
var s = doc.PDFSettings; s.Bleed = 30000; r.Rectangle.SetRadius(5);
return new { was, now = r.Outline.Width, wide = r.SizeWidth, bleed = s.Bleed, radius = r.Rectangle.CornerUpperLeft };""")
    rounded = {name: round(one, 3) for name, one in said.items()} if "refused" not in said else said
    live.expect("lengths", rounded, {"was": 0.5, "now": 0.25, "wide": 50, "bleed": 30000, "radius": 5})
    live.done("a zoom", live.tool("set_zoom", percent=150))
    live.fact("the zoom", live.code("return app.ActiveWindow.ActiveView.Zoom;"))
    live.done("a dimension", live.tool("create_dimension", type="horizontal", points=[[10, 10], [60, 10]], textX=35, textY=2))
    live.fact("a dimension's words", live.code("return page.Shapes[1].Dimension?.TextShape?.Text?.Story.Text;"))
    live.done("a picture of it", live.tool("preview", range="page"))


def words(live):
    live.fresh()
    live.done("Armenian", live.tool("create_text", text="Խանութ 24", x=20, y=200, font="Arial", size=36))
    kept = live.code('var s = page.Shapes[1].Text.Story; return s.Font + ": " + s.Text;')
    live.expect("Armenian as it was written", str(kept).strip(), "Arial: Խանութ 24")
    live.fact(
        "Armenian in a font without its letters", live.tool("create_text", text="Խանութ 24", x=20, y=180, font="Impact", size=36)
    )
    live.fact(
        "words put inside a shape",
        live.code("""
var o = layer.CreateEllipse2(60, 100, 30, 20); var t = layer.CreateArtisticText(20, 60, "Cut from steel", Font: "Arial", Size: 14);
try { return o.PlaceTextInside(t)?.Type.ToString(); } catch (Exception e) { return e.Message; }"""),
    )
    live.done("letters as curves", live.tool("convert_text_to_curves", all=True))


def nothing(live):
    """Work that has nothing to do."""
    for tool, asked in (
        *((one, {"indices": [1, 2]}) for one in ("trim_shapes", "intersect_shapes", "weld_shapes", "combine_shapes")),
        ("clear_effect", {"index": 1, "effect": "all"}),
        *((one, {"index": 1}) for one in ("extract_powerclip", "ungroup_shapes", "break_apart_shapes")),
    ):
        live.fresh()
        live.code("layer.CreateRectangle2(10, 10, 10, 10); layer.CreateRectangle2(100, 100, 10, 10); return 0;")
        said = live.tool(tool, **asked)
        live.fact(tool, [said.get("refused", "taken")[:200], live.code("return page.Shapes.Count;")])
    live.fresh()
    live.code("""
layer.CreateRectangle2(10, 10, 10, 10); layer.CreateRectangle2(30, 10, 10, 10).Locked = true;
var h = page.CreateLayer("H"); h.CreateRectangle2(50, 10, 10, 10); h.Visible = false; return 0;""")
    live.fact("a colour for all where one is locked and one hidden", live.tool("set_fill_color", all=True, color="#ff0000"))


def frames(live):
    picture = HERE / "photo.jpg"
    Image.effect_noise((900, 600), 60).convert("RGB").save(picture, quality=88)
    live.fresh()
    live.done("a photo", live.tool("import_image", path=str(picture)))
    live.code('layer.CreateEllipse2(55, 130, 30, 25).Name = "frame"; return 0;')
    live.done("a photo in a frame", live.tool("place_in_powerclip", indices=[2], containerIndex=1))
    live.expect("things in the frame", live.code('return page.FindShape("frame")?.PowerClip?.Shapes.Count;'), 1)
    live.expect("frames found by a query", live.code('return page.Shapes.FindShapes(Query: "!@com.powerclip.IsNull").Count;'), 1)
    said = live.done("a PDF of it", live.tool("export_pdf", path=str(HERE / "a.pdf"), colors="cmyk"))
    live.expect("pictures in the PDF", said.get("check", {}).get("pictures"), 1)
    for kind in ("svg", "eps", "ai", "plt", "png"):
        live.done(
            f"an export as {kind}",
            live.tool("export", format=kind, path=str(HERE / f"a.{kind}"), **({"dpi": 150} if kind == "png" else {})),
        )
    for kind in ("pdf", "svg", "eps"):
        live.fresh()
        live.done(f"an import of {kind}", live.tool("import_image", path=str(HERE / f"a.{kind}")))
        live.expect(f"something of the {kind} is there", live.code("return page.Shapes.Count > 0;"), True)


PARTS = [pdf, inks, effects, layers, dxf, changed, order, units, words, nothing, frames, tools]


def main():
    began = time.time()
    chosen = sys.argv[1:]
    HERE.mkdir(parents=True, exist_ok=True)
    with Server("--background") as server, (HERE / "said.txt").open("w", encoding="utf-8") as said:
        live = Live(server, said)
        opened = live.tool("run_code", code="return app.Version;")
        if "refused" in opened:
            print(opened["refused"])
            sys.exit(2 if opened.get("needs") else 1)
        took = round(time.time() - began, 1)
        for part in PARTS:
            if chosen and part.__name__ not in chosen:
                continue
            live.part = part.__name__
            print(live.part, flush=True)
            try:
                part(live)
            except (AttributeError, KeyError, TypeError, ValueError, OSError, ezdxf.DXFError, pypdfium2.PdfiumError) as failure:
                live.wrong.append(f"{live.part}: it broke off: {failure!r}")
        live.code(CLOSE)
        version = server.version
    receipt(
        "live",
        live.wrong,
        began,
        what="what a real CorelDRAW does of what the server asks of it",
        version=version,
        coreldraw=opened["result"],
        parts=chosen or [part.__name__ for part in PARTS],
        start_seconds=took,
        calls=live.calls,
        facts=live.facts,
    )


main()
