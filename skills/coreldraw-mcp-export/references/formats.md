# Export formats and the options that apply

`export` takes `format` without the leading dot. Everything else is optional.

## Vector formats

`pdf`, `svg`, `svgz`, `eps`, `ai`, `dxf`, `plt`, `wmf`, `emf`

- No size argument is needed or used — vector output keeps the document geometry.
- What goes out is said as for every export: the shapes named, a `layer`, or `range`.
- `dxf` is a CAD interchange format: it carries lines and curves, not fills or effects. Use it when
  the consumer is a laser cutter or a CAD tool, and tell the user what it drops.
- `svg`/`svgz` are the portable choice for web and for re-import; text stays text unless converted
  to curves, so a consumer without the font will substitute it.

## Raster formats

`png`, `jpg`/`jpeg`, `tif`/`tiff`, `gif`, `bmp`, `webp`, `psd`, `pcx`, `tga`

A size is mandatory: `dpi` between 18 and 1200, or `width`/`height` in pixels given **together**.
`width` and `height` override `dpi`.

| Option | Default | Applies to | Meaning |
|---|---|---|---|
| `dpi` | — | all raster | resolution relative to the document's physical size; 18–1200 |
| `width` / `height` | — | all raster | pixel size, overrides `dpi` |
| `transparent` | `false` | formats with alpha (png, webp, tiff, psd) | transparent background |
| `antiAliasing` | `normal` | all raster | `none`, `normal`, `supersampling` |
| `colors` | `rgb` | all raster (`cmyk`: tiff, jpg, psd; `bw`: not jpg, webp, tga) | `rgb`, `cmyk`, `gray`, `bw` (black and white, no grey between) |
| `dithered` | `false` | indexed formats (gif, pcx) | dithering of the palette |
| `colorProfile` | `true` | all raster | embed/convert with the document colour profile |
| `maintainLayers` | `true` | layered formats (psd, tiff) | keep layers as separate objects |
| `compression` | `zip` | tiff, and others that support it | `none`, `zip`, `lzw` |

## Shortcut tools

| Tool | Equivalent |
|---|---|
| `export_pdf` | `export(format: "pdf")` |
| `export_png` | `export(format: "png")` |
| `export_svg` | `export(format: "svg")` |
| `export_dxf` | `export(format: "dxf")` |

They take `path` and what `export` takes for what goes out. `export_png` still needs a size and takes
`colors` (`rgb`, `gray`, `bw`), `export_pdf` takes no size. For anything
else — `jpg`, `tiff`, `eps`, `ai`, `webp`, `psd`, `plt`, `wmf`, `emf`, `gif`, `bmp`, `pcx`, `tga` —
call `export` with `format`.

## A PDF for print

`export_pdf` takes what a print shop asks for. What a call doesn't name is as in the document's own
PDF settings, and those stay as they were.

| Option | Meaning |
|---|---|
| `colors` | `native` (each as it is drawn), `rgb`, `cmyk`, `gray` |
| `bleed` | how far round the page the PDF goes on, in document units; what is drawn there fills it |
| `cropMarks` | marks where the page is cut |
| `textAsCurves` | text as its outlines in the PDF alone, for a printer without the fonts |
| `dpi` | the most its pictures keep: finer ones are brought down to this |
| `standard` | PDF/X: `x1a`, `x3` or `x4` |

## Choosing dpi

| Target | dpi |
|---|---|
| Screen / web preview | 72–150 |
| Office print, proofs | 150–200 |
| Commercial print | 300 |
| Large-format banners (viewed from distance) | 100–150 at final size |

Pixel maths when the user gives a target size instead of a dpi: `px = mm / 25.4 × dpi`. For a
90 × 50 mm card at 300 dpi that is 1063 × 591 px.

## Importing

`import_image` and `import_svg` read from `AllowedRoots`-restricted paths and place the file on the
active layer. What came in is selected, so the next tool without a selector acts on it
(`set_shape_size`, `move_shape`); the answer has its size and place. SVG arrives as curves —
recolour with `set_fill_color`, `set_outline_color`.
