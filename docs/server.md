# The server outside CorelDRAW

`coreldraw-mcp.exe` offers this repository's tools without the add-on. It is a program of its own that speaks MCP over
standard input and output and reaches CorelDRAW through COM. Nothing is installed in CorelDRAW, no administrator is
needed, no port is opened, and code that goes wrong stops in the server and not in CorelDRAW.

It adds what the add-on can't do from inside:

- **`run_code`**: C# against CorelDRAW's whole object model, in one call and one undo step. It compiles in about 10 ms
  once warm. A name that is wrong only by its capital letters (`Subpaths`) is put right and told of, since a CorelDRAW
  macro doesn't tell them apart, and `new ShapeRange()`, which only works inside CorelDRAW, is asked of the application;
  any other mistake is answered with its line and the names or the signature that were meant. Code that runs past its
  time limit, or that the client takes back, is stopped.
- **`search_api`**: the object model of the CorelDRAW installed here, offline: signatures, Corel's line about each member,
  constants, and the options of the export filters.
- **`list_fonts`**: the installed fonts that have every letter of a text. CorelDRAW says nothing when a font lacks
  Armenian or Cyrillic letters and sets others in their place; `create_text` and `create_paragraph_text` tell of it here.
- **`create_barcode`**: a QR code, an EAN-13, an EAN-8 or a Code 128. CorelDRAW has them in its menus and in no script. It
  is one black curve, its outlines closed and none inside the dark, so a press, a plotter and a laser take it alike. The
  answer says how wide its smallest part is and how much light it needs round it, and tells of one that phones or scanners
  begin to fail at. In `run_code` it is `Barcode(text, x, y, width)`.
- **`undo`**: the last step, or several, taken back. One `run_code` or one `batch` is one step.
- **`export_dxf` for a cutting table**: in millimetres (or `unit`), for AutoCAD 2000 (or `version`), text as curves (or
  not); `export` with the format `dxf` is the same. When CorelDRAW does not take these options the file is written all the
  same, and the answer says so. Every file is read back as a table does (`check` in the answer): its true size against
  what is drawn, pieces, holes, metres of cut, and what stops a table or spoils the work: open contours, lines on lines,
  crossings, text, a middle that falls out, what the file has and doesn't show, or only links to, and a spline told only by
  the points it goes through, which each program bends its own way between them (told from 0.2 mm on; its size here is the
  one AutoCAD gives it); and with the plate's `thickness` every hole, strip of steel and gap that is narrower, however it
  lies or bends. Contours nearer than 0.02 mm touch: no table keeps them apart. It is held to what was planned, where the
  call says it: `size`, `pieces`, `holes`, and `cutLayers`, whose names must be there. A file whose version could name its
  unit and doesn't is no clean one until `size` or the drawing itself proves its scale; R12 and R14 can't name one, and
  that is only noted. **`check_dxf`** does it to any DXF, with no CorelDRAW.
- **`export_pdf` for a print shop**: every PDF is read back as a shop does before it takes a job (`check` in the
  answer). Its pages' size and bleed are held to the drawing's and the call's. A bleed the file doesn't name, or a page
  as large as planned with its bleed that doesn't say where it is cut, is taken as asked for and looked at all the same,
  and it is noted that the shop must be told. An empty page is noted; where the drawing has something on it, it is a
  problem. A lock that asks for no password is opened, and told: as a problem where it forbids printing, or in a PDF/X.
  Along each side of a page it looks at what is seen there, whatever lies over what, through masks and in every way PDF
  mixes colours (CorelDRAW's transparencies and shadows are such): what reaches the cut line has to go on into the
  bleed, the same as it is inside, and out to its edge (where 10 mm of it stop short that is a problem, less is noted);
  and nothing thin may lie along the line. The things of a pattern, of one size one behind the other, may end there:
  that is noted, for the page is good as long as the next one follows. What the cut goes through before the bleed's edge
  (a round, a word, a line's end), or what comes just to the line, is noted too: only whoever drew it knows whether it
  is meant so. What is printed inside a line that is cut along itself (a thin closed one in an ink called CutContour,
  Dieline or the like, in whatever language) has to go on past that as well, by a mm at least. It tells how near the
  rest comes, the colours by kind (black alone is gray, whatever it is written in) and named inks by name (those of
  letters that are drawings of their own too), fonts that aren't in the file, the coarsest picture and the thinnest line
  as they are printed (a filled shape as thin as a hairline all along is one too, unless it is a strip of something
  wider; a thin line in an ink of its own is taken for a plotter's, unless that is an ink of a book, as PANTONE is, or
  something else is drawn in it), small letters in a black of several inks, the most ink in one place, that of things
  printed over one another added up (black that overprints a dark photo, a shadow), white set to overprint that is lost
  because what lies under it stays, other colours that become another by that, what is damaged or missing (a picture's
  data, a drawing, a font, pages, the table of contents), and the PDF/X standard the file says it keeps, to which it is
  held, asked or not: that it names the press it is made for (X-4 with its profile), and where each page is cut; that no
  colours are left to another press; that it has no lock, and in X-1a and X-3 nothing transparent and nothing packed in
  newer ways. **`check_pdf`** does it to any PDF, with no CorelDRAW, against the `size`, `bleed`, `colors`, `dpi` and
  `textAsCurves` the call says.
- **What that check doesn't see.** Pictures packed as fax, JBIG2 or JPEG 2000 aren't opened, and the answer says so, as
  it does where nobody can tell whether the bleed looks like what is inside. A page that is one picture is looked at in
  squares of 8 dots: where its ground ends at the cut, or turns into another colour, is told from 10 mm on, a round that
  only touches the cut too, and in a very coarse one it may go untold. A ground paler than about 3 % is taken for paper.
  Where two pictures meet (a photo and the strip of it that is its bleed, as a rule) they may be as different as what
  lies round these squares is, and for 4 mm by chance: a strip of another place of a busy photo may go untold. Nothing
  is said of a bit that changed in a JPEG (the format has no sum of its own to tell by), nor of a step from one colour
  to another inside one gradient or one mask. What is seen only through letters isn't looked at. A straight end shorter
  than 20 mm is only noted where a curve passes within a hair of it. What is meant to change at the cut (the spine
  between a book's two covers) is told as if it weren't. Things strewn over a page that end anywhere aren't told one by
  one, nor is one whose colour nobody can tell. Lines to cut along that are open, or smaller than 3 mm, aren't looked
  at. How near text comes is told by the box round it. Of things that lie over one another the ink told is the least
  there can be: it is added up in places a mm apart (farther where they cover more than 20 x 20 cm), and letters,
  colours not written in the four inks and inks with names of their own count as none. A PDF/X has more rules than are
  looked at (that it says whether it is trapped, for one), and no free program holds a file to all of them: a shop's own
  preflight stands above this one.
- **A look through a file holds nothing up**, whatever is in the file. It ends with the call it is for, after 120 s (or
  sooner, when a call may take less) and once it needs more than 1 GB of memory; one that doesn't end by itself is ended
  from outside. With what the last clearing left over, the server held 1.5 GB at most, and a second later 0.3 GB.
- **`page`** on `preview`, every export, `list_layers`, `list_objects` and `list_shapes`: a page by its number or name,
  looked at or written in one call; the active one stays it.
- **A CorelDRAW of its own** (`--background`): on a Windows desktop no screen shows. It never takes the focus, and it is
  never the one a person or another session works in: should Windows hand that one over, the call refuses it.
- **Dialogs never hold a call for good.** In a CorelDRAW nobody sees they are closed as Cancel would and the answer says
  so: Windows' own and the ones CorelDRAW draws itself, with its main window shown or not. One that only shows how far a
  work is stays while CorelDRAW works. In a person's own, the answer says what the dialog asks. A CorelDRAW nobody sees
  that won't let a dialog go, or answers nothing at all until the time limit, is ended.
- **What it asks as it starts is a person's to answer**: a Cancel may cost them something, the backup of a drawing among
  it. A CorelDRAW nobody sees is ended there unanswered, and the answer says what it asked. Only a message with one button
  leaves nothing to decide: it is let go on, once a start, and its words are told.
- **Corel's own window is read, not guessed at.** Its sign-in, its terms, a licence that has ended and mere word of a
  licence come in windows that look alike to Windows. Where the page in it, by Corel's own list of its pages, only says
  that the licence has days left, or that a sign-in may wait, CorelDRAW is let go on by the button there that does no
  more, and the answer says so. All the rest is a person's.
- **A registration a newer CorelDRAW took along is named.** Installed beside an older one, it takes over what Windows
  knows of the older one's object model, and once it is removed no program can drive the older one. The answer says so,
  and that a repair of CorelDRAW puts it right.
- **A broken link is made anew.** When CorelDRAW was closed, the next call starts one and says so. When only the link to
  it broke, the answer says that CorelDRAW stands, and the next call links to the same one, with all that is open in it;
  only one that nobody sees and that hangs, or lets nobody in, is ended. The server's own end links to it anew too, for
  what isn't saved. One it attaches to is set right first, unless another session's code or batch runs in it: a step an
  earlier session left open is closed, and the screen it had switched off is drawn again.
- **What an answer says was done was done.** That a save was refused or broke off (a full disk) CorelDRAW says only in a
  window; here it is a failure, for the file itself is asked whether it ends as a whole one does. A document with changes
  is closed only when the call says whether to keep them. To look at a drawing, or export it, is no change to save.
- **An export is whole or isn't there.** CorelDRAW writes it in a hidden folder beside its place, and all its files go
  there or none: half a DXF never stands where yesterday's whole one was. DXF, PDF, SVG, PNG and JPEG say by their end
  whether they are whole; in another format one is not kept when a window came up meanwhile.
- Pictures of a page (`preview`, `export_png`) show the page, and not only what lies on it.
- Numbers are in millimetres in every document. CorelDRAW itself gives scripts inches.

## Build

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File build.ps1
```

It takes a few seconds, writes `dist\coreldraw-mcp\` and prints the program's path. The server is built on each PC
because Corel's interop assembly may not be shipped and differs between versions. Nothing has to be there but CorelDRAW:
the C# compiler is Microsoft's, fetched once from nuget.org at a pinned version and checked against its hash.

## Connect

```powershell
claude mcp add --scope user coreldraw -- C:\path\to\coreldraw-mcp.exe
claude mcp add --scope user coreldraw -- C:\path\to\coreldraw-mcp.exe --background
```

The first works in the CorelDRAW open on the PC, or starts one. The second always has its own, unseen, which ends with
the session, so save what must stay. What was not saved by then goes into `%LOCALAPPDATA%\CorelMcp\unsaved`, as far as
the client leaves time for it: Claude Code ends a server half a second after it closes its input (measured with
2.1.357), and a program that ends abruptly may take the server with it at once. No file is written over.

## Settings

Environment variables; a switch is off at `0`, `false`, `no` or `off`.

| Variable | Default | What it does |
|---|---|---|
| `CORELDRAW_MCP_ALLOWED_ROOTS` | anywhere | Folders, `\|` between them, that file arguments must lie in. A list that can't be read holds the server back. `run_code` isn't held to it |
| `CORELDRAW_MCP_READ_ONLY` | none | Folders, written the same way, whose files the tools open and never write over: what a client sent. `run_code` isn't held to it either |
| `CORELDRAW_MCP_FOLDER` | none | The folder of the work. A file that was there already outside it is opened and never written over; new ones may be made there and written again, in a later session too, for as long as nobody else has changed them (`%LOCALAPPDATA%\CorelMcp\written` lists them). Nor is `run_code` held to it |
| `CORELDRAW_MCP_DISABLED_TOOLS` | none | Tools the client neither sees nor may call, `,` between them |
| `CORELDRAW_MCP_CODE` | on | Whether `run_code` is there. Off, together with the folders, is for work given by somebody else |
| `CORELDRAW_MCP_TIMEOUT` | 900 | The longest one call may take, in seconds; a CorelDRAW nobody sees is ended then |
| `CORELDRAW_MCP_LOG` | `%LOCALAPPDATA%\CorelMcp\logs\…` | The log file; the newest 20 are kept |
| `CORELDRAW_MCP_BACKGROUND` | off | Says that this desktop is one no screen shows (`--background` sets it) |
| `CORELDRAW_MCP_OWNER` | off | On such a desktop, ends its CorelDRAW with the server (`--background` sets it) |
| `CORELDRAW_MCP_UNSAVED` | `%LOCALAPPDATA%\CorelMcp\unsaved` | Where what is not saved goes then, as `save_documents` puts it (below) |
| `CORELDRAW_MCP_KEEPER` | off | Adds the tools of a program that keeps a CorelDRAW for its sessions (below) |

`coreldraw-mcp call TOOL [JSON]` runs one tool from a command line, `--version` names the build.

## For a program that keeps a CorelDRAW

With `CORELDRAW_MCP_KEEPER` on, four more tools, not meant for a model:

| Tool | What it does |
|---|---|
| `start_coreldraw` | Attaches to the CorelDRAW on this desktop, or starts one; answers with its process, and with what that told as it started (`notices`: the days its licence has left, any message with one button), for a person to hear of |
| `save_documents` `{folder}` | Saves every changed document into the folder: into its own `.cdr` when that is there, any other as a new one. So a file from elsewhere or from a read-only folder stays as it was, and the changes of one that can't be written aren't lost. `{saved, new: [{of, file}], failed}`: `new` names each new file and the one it came from, if any |
| `export_web_pdf` `{path, document?}` | One PDF for a screen: every page, RGB, text as curves, pictures at 200 dpi, fewer where a page or a picture, one in a frame or on the master page too, is so large that a phone couldn't hold it (a 6 x 3 m banner: 23). The document and its own PDF settings stay as they were. `{document, pdf, pages: [{name, width, height}]}` |
| `end_coreldraw` | Closes its documents and ends it; what isn't saved by then is lost (`{lost}`). Ended and not quit, it never writes its settings over those of the CorelDRAW a person works in |

A failure only a person can help carries `"_meta": {"kind": "needs_person", "why", "asks"}`: `why` is `sign_in` (Corel's
account or licence as CorelDRAW starts), `question` (anything else it asks then, such as what becomes of a drawing after
a crash; it is never answered for them) or `dialog` (one in a person's own); `asks` is the window's words.

## How it is made

`src/CorelMcpHost` compiles the add-on's sources, without its panel, updater and HTTP server, together with its own. The
engine has a few hooks for it (`CorelBridge.InitializeHost`, `McpProtocol.Instructions` and `CompactResults`,
`ToolDescriptor.Meta`). Else it differs from the upstream's only where that did another thing than it said, so its new
versions merge:

- `trim_shapes` cuts the first shape out of every other one (it cut what was left of the first cut out of the third), and
  the boolean tools say what they made; a step that makes nothing is a failure.
- Positions are a shape's bottom-left corner, and sizes change about a corner or centre that is named: CorelDRAW's
  `PositionX` and `SetSize` follow the document's reference point, which anybody may have changed.
- `gray` is 0 (black) to 100 (white): CorelDRAW counts to 255. A colour is read in its own model and converted for the
  rest; a spot colour has its name.
- `spot` in the colour tools, and `Spot("CutContour")` in `run_code`, take a spot colour by the name a press or a cutter
  knows it by: the drawing's own, else a loaded palette's, else one from the palette files of whoever draws and of CorelDRAW
  (PANTONE, HKS, the cutters' own), loaded without being shown. One that none has is refused with the nearest names, or
  made when the call says how it looks: a palette with that one colour in `%LOCALAPPDATA%\CorelMcp\palettes`.
- What a tool sets has a name of its own (`patternIndex`, `fill`, `symbol`, `from`), for the selector's names chose the
  shapes with it. `layer` or `group` alone is refused, where it took whatever was selected; to look or export, a layer
  alone is all that is on it.
- An argument a tool doesn't have is refused by its name before anything is done, in a batch before its first step, and so
  are an index of 0 and an empty name: they were passed over, and `layers` for `layer` exported the whole page, `index: 0`
  coloured whatever was selected.
- Shapes a call names are what is shown or exported, without `range` too (the page was), and what was selected is so again
  afterwards. What CorelDRAW leaves out of a selection, locked or hidden, is a failure and no smaller file; anything else
  it leaves out is told by name (`leftOut`), for only an effect goes out with the shape it is on.
- What each drawing tool asks of CorelDRAW was read against Corel's help, and where the two differed the help was
  followed: `set_zoom` made the page a hundredth of the size, `set_fill_texture` gave the texture's name as its
  library's, a rectangle's `cornerRadius` was a share of its side, `blend_shapes` went from the second shape to the first
  and took a spacing without a path, a perspective shadow lay flat, a lens had no colour, `distort_shape` counted its
  centre from the page's corner, `skew_shape` leaned about the document's reference point.
- Several shapes that are copied, ordered, moved to a layer, framed or made a symbol go together and keep their order: one
  by one the lowest ended on top, and each was centred in the frame by itself.
- Arguments that say nothing beside the others (`steps` with `spacing`, a pattern's colours with a bitmap) are refused, and
  all that a call lacks is named at once, in a batch before its first step.
- `list_shapes`, `get_shape_info`, `set_shape_position` and `delete_shape` know every layer, and `delete_shape` more than
  one shape; it never takes the selection for them. `set_object_name` takes an index too.
- What belongs to the whole document is the master page's as well: its texts are found, replaced and made curves.
- Numbers in answers end at a millionth: CorelDRAW counts in inches, and one came as 22.535590277777779.
- An import that brings nothing in, a file that isn't there and one that doesn't open are failures.
- `save_document_as` with `version` writes a copy for an older CorelDRAW, checked by the version the file itself names;
  a document whose file is an older version's says so before and after it is saved.
- `export_pdf` takes a print shop's settings and refuses to publish without one of them, and the document's own are what
  they were afterwards, those that changed along with another too; `export` takes `colors`. Spot colours stay inks of
  their own whatever the document says (`spotColors` false mixes them), and one that something is drawn with and the file
  hasn't is a problem.
- A layer hidden on the screen is printed and exported all the same, unless its `printable` is off (Corel's help): what
  lies on one is told in the `check` of a PDF or a DXF, and in `set_layer`.

```powershell
dotnet build src/CorelMcpHost/CorelMcpHost.csproj -c Release -p:CorelDrawVersion=25
dotnet test src/CorelMcpHost.Tests/CorelMcpHost.Tests.csproj -p:CorelDrawVersion=25
```

`CorelDrawVersion` is 25 for CorelDRAW 2024, 26 for 2025, 27 for 2026. The tests need its interop assembly and no
CorelDRAW running: they use one that isn't there (`FakeCorel`) and real message boxes on a hidden desktop. `ToolCalls.txt`
there has what every drawing tool asks of CorelDRAW and answers, call by call: whoever changes one reads the difference
against Corel's help (`search_api`) and writes it down. A new version of the compiler is one change in three places:
`build.ps1` (its version and hash) and both `.csproj` files.

## What is proven

Whatever needs no CorelDRAW is held to other programs by the scripts in `checks/`. Each is run with
[uv](https://docs.astral.sh/uv/) (`uv run checks/edges.py`), asks the built server (`dist`, or the one `CORELDRAW_MCP_EXE`
names) as a client does, takes a minute or two, and leaves its numbers, and whatever it found wrong, in `docs/proofs/`.

| Check | What it holds to what |
|---|---|
| `tests.py` | The unit tests, the server's and those of the tools it shares with the add-on |
| `fonts.py` | What `list_fonts` says of the fonts on this PC, to the letter tables in the font files |
| `codes.py` | The squares and bars of `create_barcode`, to python-qrcode and python-barcode, and that zxing reads each |
| `contours.py` | What `check_dxf` finds too thin in random plates, or touching, and their sizes and metres of cut, to shapely |
| `drawings.py` | How large and how long it makes random lines, arcs, ellipses, splines of every kind and blocks in blocks, in every version and unit, to ezdxf and scipy |
| `edges.py` | What `check_pdf` says of the cut line of random pages, to how MuPDF and PDFium draw them |
| `facts.py` | What it tells of random pages besides the cut line, to MuPDF: colours and inks, the thinnest line, the coarsest picture and missing fonts of things that are hidden, cut off, white, in patterns or in drawings of their own; white that overprints and is lost; how much ink comes together, and where |
| `crossings.py` | What it says of random things that end by the cut line or in the bleed, of labels whose ground does or doesn't go on past the line they are cut along, and of pictures that turn into another colour there, to how they were made |
| `patterns.py` | What it says of random pages full of stripes, bricks, confetti and ten more: nothing bad of one that goes on through the bleed, and every side of one that is cut off at the line or within the bleed |
| `photos.py` | What it says of photos up to the cut line: nothing bad of a bleed made of the photo itself (turned over, drawn out, blurred, half as fine, packed anew), and each side whose bleed is plainly something else |
| `pictures.py` | What it says of the data of random pictures in every packing: whole, cut off, a few bytes changed |
| `locks.py` | What it says of random pages that qpdf has locked in each of the seven ways, to what it says of them open |
| `pdfs.py` | What it makes of other people's PDFs, their colours, thinnest lines and coarsest pictures too, to MuPDF: 7 that CorelDRAW 12 to 2026 had made, 6 of Word's, a scanner's and ReportLab's, 1,134 of Mozilla's pdf.js |
| `harm.py` | Small PDFs and DXFs that say very much: each is looked through or given up in the time a call may take and in its room, and at once when the call is taken back |

On CorelDRAW 2024 (25.2.1) alone: the build, the protocol, the compiler, the stops, the dialogs, that a CorelDRAW
started with `--background` has all its windows on the hidden desktop, and that one which stops at its sign-in is ended
and told of in 11 s. Every page Corel keeps on a PC for that window, a subscription's and a trial's, was shown in a
stand-in's: those that only tell of days left, and the sign-in where it may wait, are passed, no other is. It was built
against 2026's interop too (27.3), whose object model is 2024's but for two more file versions, and has not run there;
2025's was not at hand. How a whole file ends was read off real ones: the 185 drawings and templates that come with
CorelDRAW, and 939 SVG files it had exported (6 of them in UTF-16).

Not tried live yet, for the CorelDRAW at hand was not signed in: drawing, pictures, exports (the DXF's options among
them) and saving, two hidden CorelDRAWs at work at once, and one beside a person's own. Where a CorelDRAW opens,
`checks/live.py` tries the first four in one that it starts unseen: every call of the tests' `ToolCalls.txt`, then
whether what it exports, saves and cuts out is what was drawn. To look at first: which windows CorelDRAW draws itself
for a question and which for its progress (they are told apart by whether the main one takes input and whether CorelDRAW
works); then what it asks after one was ended with work open. Its automatic backups stand in one list for the user,
whichever CorelDRAW made them (`FileRecovery` in the registry), and the next to start asks about them: a hidden one
could stop at that question, or answer it for the person whose backup it is. Then what a document says of its changes
(`Dirty`): once saved, once a file of an older version was opened, once its unit or PDF settings were set. Then whether
a good export in a format without an end (PLT, EPS, AI) brings up a window: it would be taken for a broken one.
