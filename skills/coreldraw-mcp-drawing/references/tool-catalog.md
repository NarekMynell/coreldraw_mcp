# Tool catalogue — every tool and the arguments it takes

Generated from `tools/list` by `docs/generate-tool-catalog.ps1`; do not edit by hand.
Rebuild with `docs/dump-tools.ps1`, then `docs/generate-tool-catalog.ps1`, after any tool change.

**Must pass** is the `required` list of the tool schema: a call without one of these arguments
is rejected. **Optional** arguments may all be omitted; the tool has a default for each.
`selector` in the Optional column stands for the shape selector described below.
A dash (`—`) in Must pass means the tool needs no named argument at all: it creates
something from nothing, acts on the current selection, or only reads state.

This file answers *what do I have to pass*. The rules that decide *whether the result is
right* — units, moving indices, which tools work on the selection, the traps —
are in `tool-reference.md`, and the working order is in `../SKILL.md`.

## The selector

Tools marked `selector` accept the same optional arguments: `index`, `indices`, `name`, `type`, `all`, `layer`, `group`.
`indices` is an explicit list of 1-based indices in the target container and wins over
`index`, `name`, `type` and `all`; without `indices`, `index` wins over the filters. `name`,
`type` and `all` filter inside `group`, else inside `layer`, else in the active layer; with
none of them the tool uses the current CorelDRAW selection. `layer` and `group` on their own
select nothing. For `preview`, the selector is only meaningful with `range:"selection"`; the
default `range:"page"` renders the whole active page.

## Documents and pages

| Tool | Must pass | Optional | What it does |
|---|---|---|---|
| `create_document` | — | `unit` | Create a new CorelDRAW document. Sets the document unit (default mm) and returns document info. |
| `open_document` | `path` | `unit` | Open an existing .cdr file and return its info. CorelDRAW does not keep the document unit in the file when it was set programmatically — the document reopens in inches — so pass 'unit' to set it again after opening. |
| `save_document` | — | — | Save the active document to its current file name. |
| `save_document_as` | `path` | `version` | Save the active document under a new path, leaving the original file untouched. The document stays open, as the new file; with 'version' it stays the old one, and a copy for an older CorelDRAW is written. |
| `close_document` | — | `save` | Close the active document. One with changes needs 'save': true writes them into its file first, false gives them up. |
| `list_documents` | — | — | List the documents open in CorelDRAW, with their paths, page counts and which one is active. |
| `get_document_info` | — | — | Get info about the active document (name, path, unit, page count). |
| `get_document_state` | — | `includeShapes`, `shapeLimit` | Get the active document in one call: unit, pages, the active page's layers (with the active one) and the active layer's shapes. Use it instead of chaining get_document_info, list_layers and list_shapes. |
| `get_pages` | — | — | List the pages of the active document: 1-based index, name, width and height in document units, and which page is active. |
| `add_page` | — | `count` | Append one or more pages to the active document. |
| `set_active_page` | — | `index`, `name` | Make one of the document's pages the active one, so that every page-scoped tool (layers, guides, shape selectors and export range 'page') works on it. Give either 'index' (1-based) or 'name'. |
| `set_page_size` | `width`, `height` | — | Resize the active page, in the document unit. |
| `set_page_orientation` | `orientation` | — | Switch the active page between portrait and landscape. |
| `set_document_unit` | `unit` | — | Change the unit used for every coordinate and size in this document. |

## Batch

| Tool | Must pass | Optional | What it does |
|---|---|---|---|
| `batch` | `operations` | `continueOnError`, `undoGroup`, `optimize` | Run several tools in one request, on one CorelDRAW UI-thread call and, by default, in one undo group. Use it for a sequence of edits instead of one call per shape. Optionally, give an operation 'groupAs' to group the shapes that operation creates under that name at the end of the batch; without it the shapes stay loose. 'groupAs' only collects shapes created inside the batch — to group objects that already exist, call group_shapes instead. Operations run in order and every one is reported; an unknown, disabled or nested 'batch' operation rejects the whole batch before anything is changed. |

## Drawing primitives, curves and imports

| Tool | Must pass | Optional | What it does |
|---|---|---|---|
| `create_rectangle` | `left`, `top`, `right`, `bottom` | `cornerRadius` | Create a rectangle on the active layer. Coordinates are in the document unit and measured from the page's bottom-left corner, with Y growing upwards. The new shape carries CorelDRAW's default outline — call set_outline_none for a stroke-free fill. |
| `create_ellipse` | `left`, `top`, `right`, `bottom` | — | Create an ellipse on the active layer. Coordinates are in the document unit, with Y growing upwards from the page's bottom-left corner. The new shape carries CorelDRAW's default outline — call set_outline_none for a stroke-free fill. |
| `create_line` | `startX`, `startY`, `endX`, `endY` | — | Create a straight line segment on the active layer. Coordinates are in the document unit. |
| `create_polygon` | `cx`, `cy`, `radius`, `sides` | — | Create a regular polygon on the active layer. The first vertex lies on the positive X axis, so 'sides': 4 already yields a diamond (its vertices sit on the axes) — rotate by 45 for a square. The new shape carries CorelDRAW's default outline. |
| `create_star` | `cx`, `cy`, `radius`, `points` | `innerRatio` | Create a star on the active layer. The outline is built from 2 x 'points' vertices alternating between 'radius' and 'radius' x 'innerRatio', with the first ray pointing straight up — the shape CorelDRAW's Star tool produces. The new shape carries CorelDRAW's default outline — call set_outline_none for a stroke-free fill. |
| `create_spiral` | `left`, `top`, `right`, `bottom` | `revolutions`, `spiralType`, `growthRate` | Create a spiral on the active layer. Coordinates are in the document unit. |
| `create_graph_paper` | `left`, `top`, `right`, `bottom` | `columns`, `rows` | Create graph paper (a grid of rectangles) on the active layer. |
| `create_curve` | `points` | `mode`, `closed` | Create a polyline or Bezier curve on the active layer. 'points' is an array of points; each point is [x, y] or an object { x, y, c1x, c1y, c2x, c2y }, where c1x/c1y is that point's INCOMING control handle and c2x/c2y its OUTGOING one. A handle the caller omits is smoothed with a Catmull-Rom tangent through the neighbouring points, which reproduces the Freehand / Pen / Bezier tools; with 'closed' the closing seam is smoothed as well. |
| `create_connector` | `from`, `to` | `type`, `cornerRadius` | Create a connector between two points on the active layer. 'type' is 'straight' (default), 'rightAngle', 'bspline' or 'bezier'. |
| `create_dimension` | `points` | `type`, `textX`, `textY`, `precision`, `placement`, `prefix`, `suffix`, `textSize` | Create a dimension line on the active layer. 'type' is 'horizontal', 'vertical', 'slanted' (parallel dimension) or 'angular'. 'points' holds two points for the linear types and three (centre, first, second) for 'angular'. |
| `import_image` | `path` | — | Import a bitmap or vector file into the active layer (auto-detects the format). What came in is selected afterwards. |
| `import_svg` | `path` | — | Import an SVG file into the active layer. What came in is selected afterwards. |
| `list_shapes` | — | `layer` | List the shapes on a layer in stacking order, 1-based from the top, with name, type, size and bottom-left corner. |
| `get_shape_info` | — | `index`, `name`, `layer`, `group` | Get one shape's properties, selected by 1-based index or by name. |
| `delete_shape` | — | selector | Delete the shapes the call names, never the mere selection. To regroup, reorder or move an existing object, use group_shapes, order_shape or move_shapes_to_layer instead: deleting and recreating it changes the artwork and loses anything the new shape does not reproduce. |

## Text

| Tool | Must pass | Optional | What it does |
|---|---|---|---|
| `create_text` | `text`, `x`, `y` | `font`, `size`, `alignment` | Create artistic text on the active layer. Coordinates are in the document unit. When 'font' or 'size' are omitted, CorelDRAW's own defaults are used. |
| `create_paragraph_text` | `left`, `top`, `right`, `bottom`, `text` | `font`, `size`, `alignment` | Create paragraph text inside a rectangular frame on the active layer. |
| `get_text` | — | — | List every text object in the document, across all pages, with its content. |
| `replace_text` | `find`, `replace` | — | Find and replace a substring across every text object in the document, on all pages. |
| `convert_text_to_curves` | — | selector | Convert the chosen texts to curves (paths), inside groups and PowerClips too; with nothing chosen, every text of the document. |
| `convert_text_type` | — | selector, `textType` | Convert text objects between artistic and paragraph text. |
| `fit_text_to_path` | — | selector, `pathIndex`, `pathName` | Fit the selected text object to a path (text on a curve). |
| `place_text_inside` | — | selector, `containerIndex`, `containerName` | Place a text object inside a closed shape (text in a shape). Only paragraph text can be placed inside a shape. |

## Fill, outline, colour and transparency

| Tool | Must pass | Optional | What it does |
|---|---|---|---|
| `set_fill_color` | — | selector, `color`, `cmyk`, `gray` | Apply a uniform fill. Give 'color' as hex ("#FFCC00"), or 'cmyk' as "C,M,Y,K", or 'gray' as 0-100. |
| `set_fill_none` | — | selector | Remove the fill so the shape becomes transparent inside. |
| `set_fill_gradient` | — | selector, `from`, `to`, `gradientType`, `angle`, `steps`, `midpoint` | Apply a two-colour fountain (gradient) fill. |
| `set_fill_pattern` | — | selector, `patternType`, `pattern`, `patternIndex`, `foreground`, `background`, `fillWidth` | Apply a pattern fill (two-colour, full-colour or bitmap pattern). |
| `set_fill_texture` | — | selector, `library`, `texture` | Apply a texture fill from one of CorelDRAW's texture libraries. |
| `set_fill_postscript` | — | selector, `fill`, `fillIndex` | Apply a PostScript fill by name or by index. |
| `set_outline_color` | — | selector, `color`, `cmyk`, `gray` | Set the outline colour. Same colour arguments as set_fill_color. |
| `set_outline_width` | — | selector, `width` | Set the outline width, in the document unit. |
| `set_outline_none` | — | selector | Remove the outline from shapes, leaving a pure fill. Takes the usual shape selector (index / name / type / all); with no selector it applies to the current selection. |
| `list_arrowheads` | — | — | List the arrowhead presets CorelDRAW offers for outlines: index, name and display name. Use one of these with set_outline_arrow instead of drawing an arrowhead with extra line segments. |
| `set_outline_arrow` | — | selector, `start`, `end` | Put a real CorelDRAW arrowhead on the start and/or end of the outline. This is the correct way to draw an arrow: do not add separate lines for the head. Use list_arrowheads for the available names; 'start' and 'end' accept a name, a display name or an index, and 'none' removes the arrowhead. Arrowheads scale with the outline width, so set_outline_width controls their size. |
| `set_transparency` | — | selector, `percent` | Apply a uniform transparency to the fill. |
| `clear_transparency` | — | selector | Remove any transparency from the shapes. |
| `get_shape_color` | — | selector | Report the fill and outline of the shapes that match the selector, including the colour values (hex, RGB and CMYK) of uniform and fountain fills. |

## Transform and edit

| Tool | Must pass | Optional | What it does |
|---|---|---|---|
| `set_shape_position` | `x`, `y` | `index`, `name`, `layer`, `group` | Move a shape so that its bottom-left corner lies at x, y. |
| `set_shape_size` | — | selector, `width`, `height` | Resize shapes to an absolute width and height, in the document unit. The bottom-left corner of each stays where it is. |
| `scale_shape` | — | selector, `factor`, `factorY` | Scale shapes by a factor around their own centre. |
| `move_shape` | — | selector, `dx`, `dy` | Move shapes by a relative offset, in the document unit. |
| `rotate_shape` | — | selector, `angle`, `centerX`, `centerY` | Rotate shapes by an angle in degrees (counter-clockwise). Optionally around an explicit point, otherwise around each shape's centre. |
| `skew_shape` | — | selector, `angleX`, `angleY` | Free transform: skew shapes by horizontal and vertical angles in degrees. The other free transform handles are covered by move_shape / set_shape_size / rotate_shape. |
| `duplicate_shape` | — | selector, `count`, `offsetX`, `offsetY` | Duplicate shapes one or more times, each copy offset from the previous one. |
| `clone_shape` | — | selector, `offsetX`, `offsetY` | Create a linked clone of each shape that matches the selector. Changes to the master are propagated to its clones. |
| `order_shape` | — | selector, `position` | Move shapes in the stacking order: front, back, forward or backward. |
| `align_shapes` | — | selector, `align`, `to` | Align the shapes that match the selector against the page or the page centre. |
| `copy_properties` | — | selector, `sourceIndex`, `sourceName`, `fill`, `outlineColor`, `outlinePen`, `textAttrs` | Attributes eyedropper: copy fill, outline and/or text attributes from a source shape onto the shapes that match the selector. |
| `set_locked` | — | selector, `locked` | Lock or unlock the objects that match the selector (lock icon in the Objects docker). A locked object cannot be selected or edited, so unlock by passing 'index', 'name' or 'all' — a locked object can no longer be picked up by the current selection. |
| `fillet_shape` | — | selector, `radius` | Round the corners (nodes) of the selected curves. |
| `chamfer_shape` | — | selector, `distanceA`, `distanceB` | Chamfer (cut) the corners of the selected curves. |
| `scallop_shape` | — | selector, `radius` | Scallop the corners of the selected curves. |

## Selection, boolean and grouping

| Tool | Must pass | Optional | What it does |
|---|---|---|---|
| `select_shapes` | — | selector | Select shapes in CorelDRAW so that the user sees them highlighted. Most tools no longer need a prior selection: they take the same selector, including 'indices'. Give 'indices' to select several specific shapes at once, or index / name / type, or all=true for the whole active layer. |
| `clear_selection` | — | — | Deselect everything in the document. Tools that take no shape selector then have nothing to act on until something is selected again. |
| `get_selection` | — | — | List the shapes currently selected in CorelDRAW. |
| `group_shapes` | — | selector | Group the shapes that match the selector into a single group. The existing shapes are moved into the group unchanged: nothing is deleted or recreated, and their geometry, fill, outline, effects and stacking order stay as they are. Give 'group' to group objects inside an existing group as a nested group, without ungrouping the parent. |
| `ungroup_shapes` | — | selector, `path`, `deep` | Break selected groups apart into their child shapes. By default exactly one level is broken, so nested groups — including the groups CorelDRAW builds for text effects — stay intact; pass 'deep': true to break every level. Use 'path' to address one group by its list_objects path. The children are kept unchanged; nothing is recreated. |
| `combine_shapes` | — | selector | Combine two or more shapes into a single curve. |
| `break_apart_shapes` | — | selector | Break shapes apart: a curve into a shape for each sub-path, a text into its lines, words or letters. |
| `weld_shapes` | — | selector | Weld two or more shapes into one. |
| `trim_shapes` | — | selector | Cut the first shape out of each of the others; the first one is gone afterwards. 'indices' say which comes first. |
| `intersect_shapes` | — | selector | Keep only the intersection of two or more shapes. |
| `move_shapes_to_layer` | `layer` | selector, `from` | Move the selected (or matched) shapes onto another layer. |

## Effects

| Tool | Must pass | Optional | What it does |
|---|---|---|---|
| `blend_shapes` | — | selector, `steps`, `blendMode`, `spacing`, `angle`, `loop`, `rotateShapes` | Blend two shapes together. Use the selector, including 'indices', or select exactly two shapes; the first one receives the blend and the second is the destination. |
| `contour_shape` | — | selector, `direction`, `offset`, `steps` | Add a contour (offset outline) effect to the selected shapes. |
| `drop_shadow` | — | selector, `shadowType`, `opacity`, `feather`, `offsetX`, `offsetY`, `color`, `cmyk`, `gray` | Add a drop shadow to the selected shapes. 'shadowType' is 'flat' (default), 'bottom', 'top', 'left' or 'right'. |
| `envelope_shape` | — | selector, `mode`, `preset`, `keepLines` | Apply an envelope effect to the selected shapes. 'mode' is 'horizontal' (default), 'original', 'putty' or 'vertical'. |
| `extrude_shape` | — | selector, `extrudeType`, `depth`, `vpX`, `vpY`, `shading`, `bevelDepth` | Extrude the selected shapes. 'extrudeType' is 'smallBack' (default), 'smallFront', 'bigBack', 'bigFront', 'backParallel' or 'frontParallel'. |
| `lens_shape` | — | selector, `lensType`, `rate` | Apply a lens effect to the selected shapes. 'lensType' is 'magnify' (default), 'fishEye', 'wireframe', 'colorLimit', 'colorAdd', 'invert', 'brighten', 'tintedGrayscale', 'heatMap', 'transparency' or 'customColorMap'. |
| `distort_shape` | — | selector, `distortType`, `originX`, `originY`, `amplitude`, `angle`, `frequency`, `random`, `smooth`, `local` | Apply a distortion to the selected shapes. 'distortType' is 'pushPull' (default), 'twister' or 'zipper'. |
| `adjust_color` | — | selector, `adjustment`, `gamma`, `levels`, `cyan`, `magenta`, `yellow`, `shadows`, `midtones`, `highlights`, `preserveLuminosity`, `brightness`, `contrast`, `intensity`, `hue`, `saturation`, `lightness` | Apply a colour adjustment (menu Effects > Adjust) to the selected shapes. |
| `clear_effect` | — | selector, `effect` | Remove an interactive effect from the selected shapes. 'effect' is 'blend', 'contour', 'distortion', 'dropShadow', 'envelope', 'extrude', 'lens', 'perspective', 'textOnPath', 'innerShadow', 'custom' or 'all'. |
| `flatten_effects` | — | selector | Flatten every interactive effect on the selected shapes into plain curves. |
| `separate_shape` | — | selector | Separate the selected shapes from their effects (the inverse of Apply). |

## Symbols and PowerClip

| Tool | Must pass | Optional | What it does |
|---|---|---|---|
| `convert_to_symbol` | `symbol` | selector | Convert the shapes that match the selector into a symbol (the Symbol Manager). |
| `revert_symbol_to_shapes` | — | selector | Revert the symbol instances that match the selector back to plain shapes. |
| `place_in_powerclip` | — | selector, `containerIndex`, `containerName`, `center`, `lock` | Place the shapes that match the selector inside a PowerClip container. |
| `extract_powerclip` | — | selector | Extract the contents of the PowerClip containers that match the selector. |

## Objects, names and groups

| Tool | Must pass | Optional | What it does |
|---|---|---|---|
| `list_objects` | — | `layer`, `group` | List the objects of a layer as a tree, including the contents of groups. 'layer' defaults to the active layer; 'group' lists one group instead of the whole layer. Every entry carries the 'path' accepted by set_object_name and by the 'group' argument of the other tools. |
| `set_object_name` | `name` | `path`, `index`, `layer` | Name an object or a group, by its 'index' on the layer or by 'path' as reported by list_objects: "Layer / Group / Object". When the first element is not a layer name the path is taken relative to the active layer (or to 'layer'). |

## Layers, guides, grid and view

| Tool | Must pass | Optional | What it does |
|---|---|---|---|
| `create_layer` | `name` | — | Add a new layer to the active page, above the existing ones. |
| `set_active_layer` | `name` | — | Make a layer the active one, so new shapes are created on it. |
| `list_layers` | — | — | List the layers of the active page in stacking order, with their names, visibility and editability. |
| `delete_layer` | `name` | — | Delete a layer of the active page together with every shape on it. CorelDRAW refuses to delete the last remaining layer. |
| `set_layer` | `name` | `visible`, `editable`, `printable`, `rename` | Change layer properties: visibility, editability (lock), printability or name. |
| `add_guide` | — | `type`, `position`, `x`, `y`, `angle`, `positions` | Add guides to the active page. 'type' is 'horizontal' (default), 'vertical' or 'slanted'. For horizontal/vertical give 'position'; for slanted give 'x', 'y' and 'angle'. 'positions' adds several parallel guides at once. |
| `list_guides` | — | `type` | List the guides of the active page: orientation (horizontal or vertical) and position in document units. |
| `delete_guides` | — | `type` | Delete guides from the active page — all of them, or only the horizontal or vertical ones. |
| `set_grid` | — | `visible`, `spacingX`, `spacingY`, `gridType`, `snap` | Show, hide and configure the document grid (spacing, dot or line, snapping). |
| `set_zoom` | — | `percent`, `fit`, `originX`, `originY` | Zoom and/or pan the active view of the active document. 'percent' sets the zoom level (100 = 100%), 'fit' uses one of CorelDRAW's own Fit commands, and 'originX'/'originY' move the view origin in document units (pan). |

## Export and preview

| Tool | Must pass | Optional | What it does |
|---|---|---|---|
| `export` | `path`, `format` | selector, `range`, `dpi`, `width`, `height`, `colors`, `transparent`, `antiAliasing`, `dithered`, `colorProfile`, `maintainLayers`, `compression` | Export the active page (or the chosen shapes) to any supported file format. Raster formats need an explicit size: pass 'dpi', or 'width'/'height'. Supported formats: eps, ai, pdf, svg, svgz, dxf, plt, wmf, emf (vector); png, jpg, tiff, gif, bmp, webp, psd, pcx, tga (raster). |
| `export_pdf` | `path` | selector, `range`, `colors`, `bleed`, `cropMarks`, `textAsCurves`, `dpi`, `standard` | Publish the active page (or every one, or the chosen shapes) to a PDF file. What the call doesn't name is as in the document's own PDF settings, which stay as they are. |
| `export_png` | `path` | selector, `range`, `dpi`, `width`, `height`, `colors`, `transparent`, `antiAliasing`, `dithered`, `colorProfile`, `maintainLayers`, `compression` | Export the active page (or the chosen shapes) to a PNG file. Needs an explicit size: pass 'dpi', or 'width'/'height'. |
| `export_svg` | `path` | selector, `range` | Export the active page (or the chosen shapes) to an SVG file. |
| `export_dxf` | `path` | selector, `range` | Export the active page (or the chosen shapes) to a DXF file (for laser cutting / CAD). |
| `preview` | — | selector, `range`, `maxSize`, `format`, `inline`, `refresh` | Render a small preview of the active page (default) or of the shapes matched by the common selector, and return it inline as an MCP image plus a text block with the file path. Use this instead of export_png + reading the file to look at the drawing: one call, screen-size render, cached until the document changes. Pass refresh:true to force a new render. Not usable inside batch. |

## Server

| Tool | Must pass | Optional | What it does |
|---|---|---|---|
| `server_status` | — | — | Report MCP server status: endpoint, protocol version, tool count and uptime. |
| `server_log` | — | `lines` | Return the most recent log lines of the add-on: every tool call with its arguments and how long it took, plus export and error messages. |

