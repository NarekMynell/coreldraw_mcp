---
name: coreldraw-mcp-drawing
description: Draws and edits inside a running CorelDRAW through the coreldraw MCP server — shapes, curves, text, fills, outlines, effects, boolean operations, dimensions and connectors, layers, guides and the object tree (groups, names, paths) — with the coordinate, selector and index rules that keep the result predictable. Use when the user asks to "нарисуй в CorelDRAW", "сделай макет/визитку/логотип", "create a rectangle/text/circle in CorelDRAW", "add a drop shadow", "weld these shapes", "поменяй цвет заливки", "поставь текст по кривой", "проставь размеры", "соедини фигуры линией", "назови объекты / покажи дерево объектов", or wants an AI agent to modify the open CorelDRAW document.
---

# Drawing in CorelDRAW through MCP

Everything happens in the document that is **open in CorelDRAW**, on CorelDRAW's UI thread, and it
lands in CorelDRAW's own undo history. There is no sandbox copy: a wrong call edits the real file.

## Instructions

### Step 1: Establish the state before drawing anything

1. `get_document_state` — name, path, page count, **document unit**, pages, layers (with the
   active one) and the active layer's shapes, in one call. Use `includeShapes:false` when you
   only need the setup; `shapeLimit` caps a long shape list. `list_layers` / `list_shapes`
   remain the detailed fallbacks.
2. `set_document_unit` if the user's numbers are in mm but the document is in inches (or the
   reverse). Do this **before** computing coordinates, never after.
3. No document open (`no active document`)? `create_document` first, then `set_page_size`.

### Step 2: Coordinates are document units, Y grows upwards

- Origin is the **bottom-left corner of the page**; `top` is numerically larger than `bottom`.
  A 100 mm tall page: `top = 100`, `bottom = 0`.
- `get_document_info.referencePoint` is a ruler display setting. It does **not** move the origin.
- Sizes and offsets are the same unit — `set_shape_size(100, 50)` means 100 × 50 document units.
- Shapes on a page other than the first report positions in a **document-wide frame**. Address them
  by `index` or `name`, not by absolute coordinates, or call `set_active_page` first and re-read.

### Step 3: Address shapes with the common selector

Before calling a tool you have not used in this session, read its row in
`references/tool-catalog.md`: it lists the arguments a call **must** carry and the ones it may
carry, for every tool the server exposes. Skipping that step is how a call comes back
`Missing required argument 'left'`.

Almost every tool that acts on existing shapes takes the same selector arguments (the four
exceptions are called out below):

| Argument | Meaning |
|---|---|
| `indices` | explicit list of 1-based indices in the target container, e.g. `[1,3]` — wins over the other keys |
| `index` | 1-based index on the **active layer** — wins over `name`/`type`/`all` |
| `name` | shape name |
| `type` | `rectangle`, `ellipse`, `curve`, `polygon`, `text`, `group`, `bitmap` |
| `all` | every shape in the target container |
| `layer` / `group` | *where* the filters look (a layer name, or a group path like `Logo / Icon`); on their own they select nothing |
| *(nothing)* | the current CorelDRAW selection |

Four tools are narrower: `get_shape_info`, `set_shape_position`, `delete_shape` and
`convert_text_to_curves` take only `index` or `name` on the active layer — no `type`, no `all`.
Shapes **inside a group** are invisible to the selector; reach them with `list_objects` +
`set_object_name`, then address the group itself.

Multi-shape tools (blend, group, boolean) take `indices` directly, e.g. `weld_shapes` with
`{"indices": [1,3]}`. `select_shapes` is only for showing the user which shapes are involved.

**Indices move.** A new shape is inserted at index 1, and index-inserting effects (`drop_shadow`)
shift everything below. Re-read `list_shapes` after any call that creates or inserts a shape; never
reuse an index across such a call.

### Step 4: Create primitives, then fix their outline

Signatures for every `create_*` are in `references/tool-catalog.md`. Two facts that surprise
everyone:

- **`create_*` keeps CorelDRAW's default hairline outline.** For a pure fill, follow with
  `set_outline_none`. For a visible edge use `set_outline_color` + `set_outline_width`.
- **`create_polygon` with `sides: 4` is a diamond**, because the first vertex sits on the +X axis.
  For a square, create it as a rectangle, or rotate the polygon by 45°.

`create_curve` takes `[x, y]` pairs or `{ x, y, c1x, c1y, c2x, c2y }` objects, where `c1` is the
point's **incoming** handle and `c2` its outgoing one. An omitted handle is smoothed with a
Catmull-Rom tangent, so `mode: "smooth"` reproduces the Freehand/Pen feel and `polyline` stays
exact. Pass `closed: true` for a closed path.

### Step 5: Text

- `create_text` — artistic text at a baseline point (`x`, `y`).
- `create_paragraph_text` — inside a frame (`left`/`top`/`right`/`bottom`).
- Both accept `font`, `size` (points), `alignment`.
- `place_text_inside` requires **paragraph** text; CorelDRAW rejects artistic text there.
  `fit_text_to_path` puts text on an open or closed path.
- `get_text`, `replace_text` and an untargeted `convert_text_to_curves` cover **every page**. Other
  page-scoped tools follow the page active in CorelDRAW — move it with `set_active_page`.

### Step 6: Fill, outline, colour

Colours are `color` hex (`"#C9A227"`), `cmyk` (`"0,25,90,20"`) or `gray` (`0`–`100`) — the same three
forms on every fill and outline tool.

- The gradient tool's argument is `gradientType`; plain `type` still selects shapes by type.
- `set_fill_pattern` and `set_fill_postscript` read `index` as the **pattern/entry number**, while the
  selector reads the same key as the **shape** index — `{"index": 3}` means shape 3 *and* entry 3.
  Pick the shapes with `indices` instead: `{"indices": [1,3], "index": 5}` is unambiguous.
- `get_shape_color` returns fill type and colours in hex/RGB/CMYK, outline colour and the
  transparency level — use it to verify instead of assuming.
- **Arrowheads are outline ends, not extra lines.** `set_outline_arrow` (names from
  `list_arrowheads`) puts a real head at `start`/`end`; it scales with `set_outline_width`.

### Step 7: Compose

Boolean and group tools take the same selector, including `indices`; with no selector they use the
current selection. No `select_shapes` round trip is needed unless the user should see the highlight.

**Restructure in place — never rebuild the artwork.** To group, ungroup, reorder, rename or move
existing objects, call `group_shapes`, `ungroup_shapes`, `order_shape`, `move_shapes_to_layer` or
`set_object_name`; the `set_*` tools edit fill, outline and position. Nothing needs deleting and
recreating, and doing so changes the artwork: geometry, colours, effects, text, bitmaps and the undo
history are lost. `delete_shape` is for an object the user wants gone.

`group_shapes` needs at least two objects in one container; objects on different layers must be moved
with `move_shapes_to_layer` first. `ungroup_shapes` breaks one level by default, so nested and
text/effect groups survive; `path` targets one nested group, `deep:true` flattens all levels.
`group_shapes` with a `group` path nests without ungrouping the parent.

A drop shadow inserts a **group** and shifts indices; `clear_effect`, `flatten_effects` and
`separate_shape` undo or bake an effect. Never `ungroup_shapes` an effect group.

**Batch a sequence.** For several edits, call `batch` with an ordered `operations` list of
`{"tool": ..., "arguments": ...}` instead of one request per call. It runs on one UI-thread call and,
by default, in one undo group (`undoGroup:false` for per-operation undo). Check `failed` and
`skipped`: with `continueOnError:false` the first failure stops the rest. Indices still move after a
create, so name the shapes you will refer to later.

**Grouping shapes a batch creates.** When a block should move or scale as one object, tag its create
operations in the `batch` with `groupAs`, e.g.
`{"tool": "create_text", "arguments": {...}, "groupAs": "Title"}`. When the batch finishes, those
shapes are grouped and the group is named; the result lists each group under `groups` with its index.
Without `groupAs` the batch leaves the shapes loose, exactly as before. **`groupAs` only collects
shapes created by that same batch** — it never picks up objects that already exist in the drawing.
For pre-existing objects, or shapes created across separate calls, call `group_shapes` with the
selector and name the result with `set_object_name`. A group lives on one layer, and grouping shifts
indices — refer to later objects by name, not by a stale index.

### Step 8: Verify, then hand off to export

Re-read `get_document_state` / `get_shape_info` (bounding box, type, name) and `get_shape_color`
before telling the user it is done. `list_objects` gives the tree **including group contents**, with
the `path` that `set_object_name` accepts — use it before reaching into a group, and name anything
you will refer to again. For output, use the `coreldraw-mcp-export` skill.

**Look with `preview`.** When the question is composition ("does this fit / overlap / read"), call
`preview`: it returns a small image inline in the tool result, so there is no `export_png` + Read
round trip. The default renders the active page; pass `range:"selection"` with `indices`/`name` to
look at one block, or without a selector to use the current selection. The image is cached until
the document changes; CorelDRAW's own events invalidate it for manual edits too, and
`refresh:true` forces a render if one was missed. The text result reports
`changedSinceLastPreview` and `manualEditSinceLastPreview`: when the second is true, the user
edited the active document between calls — re-read `get_document_state` before overwriting their
work. Use the numeric tools above for exact positions and colours; use the image to judge the
layout. `preview` is not a deliverable and takes no `path` — `export`/`export_png` still writes the
file the user asked for.

## Examples

**Визитка 90 × 50 мм, фон + заголовок:**

```
get_document_state                         -> unit: mm, layers, shapes
set_document_unit mm                       (если нужно)
create_rectangle left=0 top=50 right=90 bottom=0
set_fill_color index=1 color="#1F1F1F"
set_outline_none index=1
create_text text="Осень" x=6 y=32 font="Arial" size=18
set_fill_color index=1 color="#C9A227"
```

**Логотип: сварить три фигуры по индексам и дать абрис**

```
weld_shapes indices=[1,2,3]
list_shapes                                -> index of the result
set_outline_color index=<i> color="#C9A227"
set_outline_width index=<i> width=2
```

**Текст по кругу:** `create_ellipse` → `select_shapes` → `create_text` → `fit_text_to_path`
(`pathName` = имя эллипса). Для текста **внутри** фигуры — `create_paragraph_text`, затем
`place_text_inside`.

## Troubleshooting

| Symptom | Cause | Fix |
|---|---|---|
| Shapes land in the wrong place or upside down | Y-up origin mistaken for screen coordinates | recompute with `bottom` < `top`, origin at bottom-left |
| `index N` hits the wrong shape | indices shifted after an insert | `list_shapes` again, then address by `name` |
| Fill invisible | default hairline outline only, or white fill on white page | `set_outline_none`, check `get_shape_color` |
| `place_text_inside` fails | artistic text passed | create paragraph text instead |
| Boolean/group acts on one shape | plain `index` picks a single shape | pass `indices: [1,3]` |
| Regrouping an existing drawing deleted and recreated its objects | the agent rebuilt the artwork instead of restructuring it | call `group_shapes` / `ungroup_shapes` / `move_shapes_to_layer` on the existing objects; never `delete_shape` + `create_*` |
| Nothing happens on a page other than the first | tool follows the active page | `set_active_page` first |
| Knife / eraser / mesh fill / Smart Drawing requested | no programmatic interface in VGCore | explain the limitation; offer `trim_shapes`, `combine`+`break_apart`, or a gradient |

## Important

- **Read before you overwrite.** `list_shapes` output is the only reliable map of indices.
- **Some toolbox items cannot be driven** (knife, eraser, freehand picking, crop, virtual segment
  delete, smudge/roughen/smooth, smart drawing, smart fill, artistic media, mesh fill, interactive
  outline width, colour harmony, eye-dropper, tables, glyphs, callouts, symmetry, rollover and the
  rest of the list in `docs/tools.md`): they have no programmatic interface in CorelDRAW's object
  model. Say so instead of improvising a fake result, and offer the nearest equivalent (`trim_shapes`,
  `combine` + `break_apart`, a gradient instead of a mesh fill).
- Undo is CorelDRAW's — a destructive call is recoverable with `Ctrl+Z`, but only if the user has
  not saved in between. Mention the change you are about to make when it is destructive (`delete_shape`,
  `delete_layer`, `combine_shapes` on a whole selection).
- Work in the unit the user speaks: convert millimetres to the document unit once, in one place,
  and keep every later number in that unit.

## References

- `references/tool-catalog.md` — **every** tool with the arguments it must be given (generated from
  `tools/list`): the signature reference, read it before an unfamiliar call
- `references/tool-reference.md` — the selector rules, the overloaded arguments and the traps
