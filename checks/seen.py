"""What MuPDF is told to draw of a page, thing by thing, as facts: each colour as it is written, how wide a line is, how fine a picture."""

import dataclasses
import math

import pymupdf
from pymupdf import mupdf

MM = 25.4 / 72
PRESS = {"Cyan", "Magenta", "Yellow", "Black"}  # inks a press has anyhow, whoever names them
KINDS = ("gray", "rgb", "cmyk", "lab")
EVERYWHERE = (-1e9, -1e9, 1e9, 1e9)

pymupdf.TOOLS.mupdf_display_errors(False)
pymupdf.TOOLS.mupdf_display_warnings(False)


@dataclasses.dataclass
class Thing:
    """One thing that is drawn."""

    what: str  # shape, line, text, gradient, picture, or stencil: a picture printed in one colour
    kinds: frozenset  # of its colour: gray, rgb, cmyk, lab, or its inks by name
    is_white: bool
    seen: tuple | None  # the box round what the page and its frames leave of it, points; None: nothing
    cover: float  # 0: it can be seen through wholly
    width: float = 0  # of a line, mm
    dpi: float = 0  # of a picture, as large as it is drawn, the lesser of the two ways
    dots: int = 0
    letters: int = 0  # how many of a text aren't spaces

    @property
    def is_there(self):
        """Whether something of it is printed."""
        return self.seen is not None and self.cover > 0 and (self.what != "text" or self.letters > 0)


def _colour(space, color):
    """Its kinds, and whether it is white; of a picture or a gradient that isn't asked."""
    if not space:
        return frozenset(), False
    parts = [mupdf.floats_getitem(color, i) for i in range(mupdf.ll_fz_colorspace_n(space))] if color else None
    if mupdf.ll_fz_colorspace_is_indexed(space):
        rgb = mupdf.ll_fz_device_rgb()
        light = min(mupdf.ll_fz_convert_color(space, parts[0], rgb, None, mupdf.fz_default_color_params)[:3]) if parts else 0
        return _colour(mupdf.ll_fz_base_colorspace(space), None)[0], light > 0.9995
    if mupdf.ll_fz_colorspace_is_device_n(space):
        names = {mupdf.ll_fz_colorspace_colorant(space, i) for i in range(mupdf.ll_fz_colorspace_n(space))} - {"None"}
        kinds = names - PRESS or ({"cmyk"} if names else set())
    else:
        kinds = {next(kind for kind in KINDS if getattr(mupdf, f"ll_fz_colorspace_is_{kind}")(space))}
    if not parts:
        return frozenset(kinds), False
    if kinds & {"gray", "rgb"}:
        return frozenset(kinds), min(parts) > 0.9995
    return frozenset(kinds), parts[0] > 99.95 if "lab" in kinds else max(parts) < 0.0005


def _rect(r):
    return r.x0, r.y0, r.x1, r.y1


def _both(one, other):
    return max(one[0], other[0]), max(one[1], other[1]), min(one[2], other[2]), min(one[3], other[3])


class _Seer(mupdf.FzDevice2):
    """A device that draws nothing, and remembers what it was to draw."""

    WORDS = (
        "fill_path stroke_path fill_text stroke_text fill_shade fill_image fill_image_mask clip_path clip_stroke_path clip_text "
        "clip_stroke_text clip_image_mask pop_clip begin_mask end_mask begin_group end_group begin_tile end_tile"
    )

    def __init__(self, page):
        super().__init__()
        for word in self.WORDS.split():
            getattr(self, f"use_virtual_{word}")()
        self.things, self._page = [], page
        self._frames, self._tiles, self._groups, self._masks = [EVERYWHERE], [], [1.0], 0
        self._through = [{}]  # a line or a stencil in a gradient comes as a frame with the gradient in it

    def _add(self, what, box, space, color, alpha, **more):
        if self._masks:
            return  # it says how much of other things is seen
        # What a pattern is made of is somewhere in what is filled with it.
        seen = self._tiles[-1] if self._tiles else _both(box, self._frames[-1])
        page = self._page
        is_whole = seen[0] <= seen[2] and seen[1] <= seen[3]
        if not is_whole or seen[2] <= page[0] or seen[0] >= page[2] or seen[3] <= page[1] or seen[1] >= page[3]:
            seen = None
        kinds, is_white = _colour(space, color)
        self.things.append(Thing(what, kinds, is_white, seen, alpha * math.prod(self._groups), **more))

    def _frame(self, box, **what):
        self._frames.append(_both(box, self._frames[-1]))
        self._through.append(what)

    # ------------------------------------------------------------ what is drawn

    def fill_path(self, _, path, even_odd, ctm, space, color, alpha, params):
        self._add("shape", _rect(mupdf.ll_fz_bound_path(path, None, ctm)), space, color, alpha)

    def stroke_path(self, _, path, stroke, ctm, space, color, alpha, params):
        self._add("line", _rect(mupdf.ll_fz_bound_path(path, stroke, ctm)), space, color, alpha, width=_width(stroke, ctm))

    def fill_text(self, _, text, ctm, space, color, alpha, params):
        self._text(text, None, ctm, space, color, alpha)

    def stroke_text(self, _, text, stroke, ctm, space, color, alpha, params):
        self._text(text, stroke, ctm, space, color, alpha)

    def _text(self, text, stroke, ctm, space, color, alpha):
        letters, span = 0, text.head
        while span:
            whole = mupdf.FzTextSpan(span)
            letters += sum(whole.items(i).ucs not in (32, 160) and whole.items(i).gid >= 0 for i in range(span.len))
            span = span.next
        self._add("text", _rect(mupdf.ll_fz_bound_text(text, stroke, ctm)), space, color, alpha, letters=letters)

    def fill_shade(self, _, shade, ctm, alpha, params):
        self._add(
            **{"what": "gradient", "box": _rect(mupdf.ll_fz_bound_shade(shade, ctm)), **self._through[-1]},
            space=shade.colorspace,
            color=None,
            alpha=alpha,
        )

    def fill_image(self, _, image, ctm, alpha, params):
        self._picture("picture", image, ctm, image.colorspace, None, alpha)

    def fill_image_mask(self, _, image, ctm, space, color, alpha, params):
        self._picture("stencil", image, ctm, space, color, alpha)

    def _picture(self, what, image, ctm, space, color, alpha):
        self._add(what, _square(ctm), space, color, alpha, **_dots(image, ctm))

    # ------------------------------------------------------------ what it is seen through

    def clip_path(self, _, path, even_odd, ctm, scissor):
        self._frame(_rect(mupdf.ll_fz_bound_path(path, None, ctm)))

    def clip_stroke_path(self, _, path, stroke, ctm, scissor):
        self._frame(_rect(mupdf.ll_fz_bound_path(path, stroke, ctm)), what="line", width=_width(stroke, ctm))

    def clip_text(self, _, text, ctm, scissor):
        self._frame(_rect(mupdf.ll_fz_bound_text(text, None, ctm)))

    def clip_stroke_text(self, _, text, stroke, ctm, scissor):
        self._frame(_rect(mupdf.ll_fz_bound_text(text, stroke, ctm)))

    def clip_image_mask(self, _, image, ctm, scissor):
        self._frame(_square(ctm), what="stencil", **_dots(image, ctm))

    def pop_clip(self, _):
        if len(self._frames) > 1:
            self._frames.pop()
            self._through.pop()

    def begin_mask(self, *_):
        self._masks += 1

    def end_mask(self, *_):
        self._masks -= 1
        self._frame(self._frames[-1])

    def begin_group(self, _, area, space, isolated, knockout, blend, alpha):
        self._groups.append(alpha)

    def end_group(self, _):
        self._groups.pop()

    def begin_tile(self, _, area, view, xstep, ystep, ctm, *more):
        self._tiles.append(self._frames[-1])
        return 0

    def end_tile(self, _):
        self._tiles.pop()


def _width(stroke, ctm):
    return abs(stroke.linewidth) * math.sqrt(abs(ctm.a * ctm.d - ctm.b * ctm.c)) * MM


def _square(ctm):
    """Where a picture lies: in the square of 1 by 1, wherever that is laid."""
    return _rect(mupdf.ll_fz_transform_rect(mupdf.ll_fz_make_rect(0, 0, 1, 1), ctm))


def _dots(image, ctm):
    """How many dots it has, none where they are one row, as a gradient is kept; and how many an inch where it has the fewest."""
    ways = (image.w, math.hypot(ctm.a, ctm.b)), (image.h, math.hypot(ctm.c, ctm.d))
    dots = image.w * image.h if min(image.w, image.h) > 1 else 0
    return {"dots": dots, "dpi": min(count * 72 / max(1e-6, length) for count, length in ways)}


def things(page):
    """What is drawn of a page of PyMuPDF's, its notes and fields too; one of its errors ends it."""
    whole = page.this if hasattr(page, "this") else page
    box = mupdf.fz_bound_page_box(whole, mupdf.FZ_TRIM_BOX)
    seer = _Seer(_rect(box))
    mupdf.fz_run_page(whole, seer, mupdf.FzMatrix(), mupdf.FzCookie())
    mupdf.fz_close_device(seer)
    return seer.things
