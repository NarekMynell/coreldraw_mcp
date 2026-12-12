# Tool reference — the rules and traps behind the signatures

Signatures live in `tool-catalog.md`: every tool, with the arguments a call must carry and the ones
it may carry. Nothing is repeated here — this file records only the behaviour that decides whether
the result is right: selector precedence, overloaded arguments, object paths, the traps. The
ultimate source of truth is `tools/list` on the running server. Coordinates are document units, Y up
from the page's bottom-left.

## Selector rules worth knowing

- **Precedence**: `indices` (an explicit list of 1-based indices) wins; otherwise `index` wins;
  otherwise `name`/`type`/`all` are applied inside the container named by `group`, else by `layer`,
  else in the active layer; with none of those the tool uses the current CorelDRAW selection.
- **`layer` and `group` do not select on their own.** They narrow where `indices`/`name`/`type`/`all`
  look. `{"group": "Logo"}` alone falls back to the current selection — pass `all: true` for "every
  object in that group".
- **Four tools take only `index` or `name`**: `get_shape_info`, `set_shape_position`, `delete_shape`
  and `convert_text_to_curves` address the active layer directly and reject `type`/`all`/`indices`.
- **`index` is overloaded in `set_fill_pattern` and `set_fill_postscript`**: those two read `index`
  as the pattern/PostScript entry number, while the selector reads the same key as the shape index.
  `{"index": 3}` therefore means *shape 3 **and** entry 3*. Pass `indices` for the shapes and `index`
  for the entry — `{"indices": [1,3], "index": 5}` is unambiguous. The `pattern` form of the fill
  avoids the number entirely.
- `convert_to_symbol` takes the **new symbol's** name in `name`, so `name` cannot also pick the
  shape there; use `indices` for the shapes.
- `rotate_shape` honours `centerX`/`centerY` only when **both** are given; one alone is ignored and
  the rotation happens around the page origin (0, 0). Same shape of trap in `extrude_shape`
  (`vpX`/`vpY`) and `distort_shape` (`originX`/`originY`).

## Object paths

A path looks like `Layer / Group / Object`; an unnamed object is addressed by its position as `[3]`.
`list_objects` + `set_object_name` are the only way to reach a shape **inside** a group: `list_shapes`
and the selector see the top level of a layer only. Groups nest up to 6 levels, deeper ones are marked
`truncated`. Naming an object (`set_object_name`) is also what makes later calls survivable — a name
does not shift when shapes are inserted, an index does.

## Dimension labels

**The label comes out in millimetres whatever the document unit is.** The tool asks CorelDRAW for
the document's unit, but 27.x ignores it for the text it generates (and normalises
`Dimension.Linear.Units` back to mm), so a two-inch line is labelled `50,80 мм`. Say the unit out
loud, or pass `suffix` to correct it. Angular dimensions need three points (centre, first, second);
a linear one needs exactly two.

## Composition and effects

- Boolean tools (`combine_shapes`, `break_apart_shapes`, `weld_shapes`, `trim_shapes`,
  `intersect_shapes`) and `blend_shapes` take the standard selector, including `indices`; with no
  selector they act on the current selection. Boolean tools need at least two shapes, blend exactly
  two. `select_shapes` is only needed to show the user the highlight.
- **`group_shapes` restructures, it does not rebuild.** The matched shapes are moved into the new
  group with their geometry, fill, outline, effects and stacking order unchanged; nothing is
  deleted or recreated. `ungroup_shapes` reverses exactly one level by default, keeping nested and
  text/effect groups intact; `path` addresses one nested group by its `list_objects` path, and
  `deep:true` breaks every level (only for an explicit full flatten). `group_shapes` with a `group`
  path creates a nested group without ungrouping the parent. Objects on different layers cannot
  share a group — `move_shapes_to_layer` them onto one layer first, then group. `groupAs` in a
  `batch` is not a substitute: it only collects shapes that the same batch creates.
- **Arrowheads are outline ends.** `list_arrowheads` returns the presets (index, name and display
  name); `set_outline_arrow` sets `start` and/or `end` to one of them, or to `none` to remove it.
  Arrowheads scale with the outline width, so `set_outline_width` controls their size. Never draw an
  arrowhead from extra line segments; `get_shape_color` reports the current `startArrow`/`endArrow`.
  Preset names are generic (`Arrowhead 1`…); the first dozen are the common open, filled and curved
  arrows, and the order can differ between CorelDRAW releases — call `preview` when the exact look
  matters.
- `fillet_shape`, `chamfer_shape` and `scallop_shape` only work on **curves** — convert a rectangle
  or a text object to curves before rounding its corners.
- `drop_shadow` inserts a **group**, which shifts every index below it: re-read `list_shapes`.
- `clear_effect` undoes one named effect, `flatten_effects` bakes every effect into curves, and
  `separate_shape` splits a shape from its effect.

## Batch

`batch` runs an ordered list of `{"tool": ..., "arguments": ...}` operations in one MCP request and
one UI-thread call. `undoGroup:true` (default) makes the whole batch one `Ctrl+Z`; `undoGroup:false`
lands each operation separately. With `continueOnError:false` (default) the first failure stops the
rest, which are reported `skipped`; the successful prefix stays applied. Nothing runs when
validation fails (unknown, disabled or nested `batch`, non-object `arguments`). Indices still move
after a create, so a later operation must not reuse a stale index. Exports, `open_document` and
`close_document` can show a dialog and consume the shared timeout. Per-operation results have
`ok`/`error`/`type`, and an oversized result is marked `truncated`.

**Optional `groupAs` on an operation** collects the shapes that operation creates and groups them
under that name when the batch finishes; the result lists each group under `groups`, with its index.
Without `groupAs` the shapes stay loose and the batch behaves as it did before. To group a logical
block, tag its create operations with the same name (`"Title"`, `"Background"`, `"Mask"`). It only
sees shapes created inside the batch — for objects that already exist, call `group_shapes`. A
CorelDRAW group lives on one layer: if a tag would span layers, the shapes outside the first layer
are left ungrouped and a warning is returned. Grouping happens after the operations, so the
per-operation `index` values describe the state before grouping.

## Preview

`preview` is the fast way to *look* at the drawing: it renders a small image (1200 px on the long
edge by default) and returns it as an MCP image content block, plus a text block with `path`,
`width`, `height`, `bytes`, `cached` and timings. There is no second call to read a file and no
`path` argument — the server writes only to its own cache. Clients that do not show image blocks
still get `path`; set `inline:false` to request the path only.

`range:"page"` (default) renders the active page; `range:"selection"` renders the shapes matched by
the selector, or the current selection when no selector is given. A selector with `range:"page"` is
rejected; `group` is rejected exactly as in the other selection tools (address a named group with
`name`). A block preview saves and restores the user's selection, unlike `export` with
`range:"selection"`, which replaces it.

The image is cached by the document, page, target, size, format, an edit revision and a shape
signature. The revision is advanced by MCP tools and by CorelDRAW's own document events
(`ShapeChange`, `ShapeMove`, `ShapeTransform`, `ShapeCreate`/`Delete`, layer and page changes), so a
fill, outline, transparency, font or text change made in the UI also forces a new render. Events
that arrive while an MCP tool is running are attributed to that tool.

The text result reports `changedSinceLastPreview` and `manualEditSinceLastPreview`. The second one
is true when the user edited the active document between two calls: re-read
`get_document_state` before overwriting their work. `refresh:true` remains the escape hatch for an
edit made outside this CorelDRAW instance, or if a document event was missed. `format:"jpeg"` uses
CorelDRAW's default quality; there is no quality argument. `preview` cannot run inside `batch` —
the batch result cap would destroy the image.

## Document state

`get_document_state` returns the document, pages, layers and the active layer's shapes in one call.
`shapeLimit` (default 200, maximum 1000) caps the shape list; `shapeCount` and `shapesTruncated`
report the rest truthfully. `includeShapes:false` skips the list entirely.

## Layers and guides

**`editable: true` removes the lock, `editable: false` sets it** in `set_layer` — the flag says what
the layer should become, not what it is.

Guides are per document; CorelDRAW keeps its guides layer with an empty shape list, so
`list_guides` reads them from the document's shape list instead.

## Server

`server_status` reports the add-on build actually running as `version` — quote it in a bug report.
`server_log` returns the recent calls with arguments and timings: `lines` accepts 1–500, default 50.
