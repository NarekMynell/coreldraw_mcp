# Changelog

All notable changes to this project are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

The patch number is bumped automatically by `installer/build-msi.ps1` whenever the add-on
sources or the WiX definition change, and the current number is kept in
[`installer/version.txt`](installer/version.txt).

## [1.0.47] - 2026-12-12

### Added

- **Real arrowheads on outlines.** `list_arrowheads` exposes the presets CorelDRAW offers (index,
  name and display name); `set_outline_arrow` puts one on the `start` and/or `end` of a line or
  curve, or removes it with `none`. Arrowheads scale with the outline width, and `get_shape_color`
  reports the current heads, so an arrow no longer has to be faked with extra line segments.

### Fixed

- **`ungroup_shapes` broke every nesting level, not one.** The tool called `UngroupAll`, which
  dissolves all nested groups recursively and pulls apart the groups CorelDRAW creates for text
  effects; one call could flatten a whole logo. It now calls `Ungroup` and leaves nested and
  text/effect groups intact unless `deep:true` is passed, and it accepts `path` to address one
  nested group — with or without the layer prefix that `list_objects` prints. `group_shapes`
  accepts a `group` path and creates a nested group without ungrouping the parent.

## [1.0.41] - 2026-12-12

### Fixed

- **The update check names a Windows Firewall block instead of a generic network error.** Some
  CorelDRAW installations carry per-executable outbound rules (`Corel-isolate: CorelDRW.exe …`)
  that stop the in-process check from reaching GitHub. The docker now says the firewall is
  blocking the connection, names the executable to allow, and links the releases page for a
  manual download. Other network failures keep their reason and get the same fallback link. The
  client-config reference documents the rule.

### Changed

- **Agents regroup existing objects instead of deleting and recreating them.** When asked to group
  or otherwise restructure a drawing, an agent could delete the objects and rebuild them inside
  groups, which changed the artwork. The drawing skill now states that `group_shapes`,
  `ungroup_shapes`, `order_shape` and `move_shapes_to_layer` move the objects that already exist
  and leave their geometry, fill, outline and effects untouched; `delete_shape` is only for an
  object the user wants removed. The tool descriptions say the same and distinguish `groupAs` in
  `batch` (which only collects shapes that same batch creates) from grouping pre-existing objects.

## [1.0.40] - 2026-11-29

### Added

- **Update check with a download-and-install offer.** The docker asks
  `api.github.com/repos/pefedotov/coreldraw_mcp/releases/latest` for the newest release
  (`CheckForUpdates`, default `true`; the **Check updates** button works even when the automatic
  check is off). When the tag is newer than the running assembly, the panel names the version and
  offers **Download & install**. Nothing is downloaded before that confirmation, and the package
  is the MSI for the installed CorelDRAW release (26 or 27) and UI language (`-ru` for Russian).
  The download is checked against the SHA-256 published in the release notes when that hash is
  present, then handed to `msiexec` with a UAC prompt. The installer closes CorelDRAW to replace
  the running add-on, so the dialog says to save work first; CorelDRAW is started again by the
  user afterwards.
- **`CheckForUpdates` in `config.json`.** `false` turns off only the automatic check when the
  docker opens; the manual button still works. The file now has eight fields; the README, the
  client-config reference and the setup skill's config table list the new one.

Published as [v1.0.40](https://github.com/pefedotov/coreldraw_mcp/releases/tag/v1.0.40).

## [1.0.39] - 2026-11-28

### Fixed

- **The MCP server now starts with CorelDRAW, not with the docker panel.** CorelDRAW calls the
  `CGS.Addon` entry point at startup only for add-on assemblies shipped as `*.CorelAddon`; the
  package carried a plain `CorelMcp.dll`, which CorelDRAW loads on demand when the docker first
  opens. A user who never opened the panel therefore had no server, and an agent had no way to
  start one. The payload is now `CorelMcp.CorelAddon` — the same .NET assembly under the
  extension CorelDRAW scans — and the docker's `hostedType` names the same file, so one loaded
  assembly serves both the startup entry point and the panel. `AutoStart` (default `true`) now
  honours its documented meaning: the endpoint comes up when CorelDRAW starts. The docker remains
  the status panel and the manual Start/Stop switch when `AutoStart` is off.

### Changed

- **The README's agent quick-start says where the skills come from.** The MSI installs the add-on
  only; the three agent skills live in `skills/` in the repository, and the copy-paste prompt now
  tells the agent to take them from there before connecting.

Built as 1.0.39 but never published; 1.0.40 carries this change.

## [1.0.38] - 2026-11-28

### Fixed

- **The installers find CorelDRAW Technical Suite.** They searched only
  `HKLM\SOFTWARE\Corel\CorelDRAW\<version>\ProgramsDir`, which Graphics Suite writes; Technical
  Suite publishes the same value under `HKLM\SOFTWARE\Corel\Corel DESIGNER\<version>\ProgramsDir`,
  so a 27.2 Technical Suite install was reported as "CorelDRAW 27 was not found" (#1). The package
  now searches both keys and the launch condition accepts either; the "not found" message, the
  build script's early check and the README support table name both suites. CorelDRAW 2019 and
  newer — 26 and 27 included — is 64-bit only, so the 64-bit registry view is still the only one
  searched.

Published as [v1.0.38](https://github.com/pefedotov/coreldraw_mcp/releases/tag/v1.0.38).

## [1.0.37] - 2026-11-28

### Added

- **`batch` tool.** Several tool calls in one MCP request, one CorelDRAW UI-thread call and, by
  default, one undo group (`undoGroup:false` for per-operation undo). Operations run in order and
  every one is reported; an unknown, disabled or nested `batch` rejects the whole batch before
  anything changes. Per-operation results are size-capped, and a soft time budget stops issuing
  work before the 120-second marshalling timeout.
- **Optional `groupAs` on batch operations.** Shapes created by an operation tagged with `groupAs`
  are collected and grouped under that name when the batch finishes; without the tag the shapes stay
  loose and the batch behaves as before. The result lists each group and its index; a tag that would
  span layers is reported as a warning and the out-of-layer shapes stay ungrouped.
- **`get_document_state`.** One read-only call returns the document, pages, layers and the active
  layer's shapes, replacing the `get_document_info` + `list_layers` + `list_shapes` chain.
  `shapeLimit` caps the shape list and `shapesTruncated` reports it.
- **`preview` tool with inline images.** One call renders the active page (or the selector's
  shapes) at 1200 px on the long edge and returns the image as an MCP content block, so an agent
  can look at the drawing without `export_png` + a second call to read the file. Renders are cached
  by document revision, CorelDRAW's own document events and a shape signature (`refresh:true`
  forces a new one); a block preview saves and restores the user's selection. The text result
  reports `changedSinceLastPreview` and `manualEditSinceLastPreview`, so an agent can tell that
  the user edited the active document between calls. `inline:false` returns only the path for
  clients that do not display image blocks.
- **`indices` in the shared shape selector.** Every selector tool can act on an arbitrary list of
  1-based indices in one call; `indices` wins over `index` and the name/type/all filters, and the
  overloaded `index` of `set_fill_pattern`/`set_fill_postscript` keeps its meaning.
- **MSI code signing.** `installer/build-msi.ps1` accepts `-PfxPath`/`-PfxPassword` or
  `-Thumbprint` (plus `-TimestampUrl`), runs `signtool sign` with an RFC 3161 timestamp and then
  `signtool verify /pa`. An unsigned build now warns instead of letting the user meet SmartScreen
  unprepared.
- `server_status` reports `logPath` — the log file actually in use, primary or fallback.
- `SECURITY.md`, `CONTRIBUTING.md`, issue forms and a pull-request template under `.github/`.
- `docs/check-docs.ps1`, run in CI, to keep the two READMEs in step and stop duplicated tables and
  hard-coded tool counts from drifting.
- **Bilingual MSI.** `installer/Strings.en-US.wxl` and `Strings.ru-RU.wxl` carry every user-visible
  string, `installer/EULA.ru.rtf` carries the Russian licence, and `build-msi.ps1 -Culture` builds
  one package per language (`CorelMcpAddon-27.msi`, `CorelMcpAddon-27-ru.msi`). The upgrade dialog
  used to be Russian inside an otherwise English package.
- **Add/Remove Programs identity.** Publisher is `pefedotov` instead of repeating the product name,
  and the entry now has an icon (`installer/app.ico`, regenerated by `installer/make-icon.ps1`),
  a *Support* link, an *About* URL and a *Comments* line.
- The docker panel names the endpoint in plain words, shows the status in colour, and has a
  **Docs** button. Failures from the Tools list and from Copy config now raise a message box
  instead of disappearing into the log pane.

### Changed

- **Boolean, group and blend tools accept the standard selector.** `combine_shapes`,
  `break_apart_shapes`, `weld_shapes`, `trim_shapes`, `intersect_shapes` and `blend_shapes` no
  longer require a prior `select_shapes`; with no arguments they still use the current selection.
- **The log file is written on a background thread**, and the docker panel coalesces a burst of
  lines into one repaint. Neither any longer competes with the COM work for CorelDRAW's UI thread;
  `server_log` and the panel still see each line immediately.
- **A tool result can carry an MCP image content block.** `McpProtocol` now recognises the reserved
  `__mcpImage` payload member, removes it from the text JSON and emits a second `{type:"image"}`
  block; every other tool serialises exactly as before. `JsonWriter.WriteString` appends clean runs
  in one call, which matters for the base64 image payload.
- **README rewritten around the user, not the architecture** (both languages): what can be asked
  for, a 60-second quick start, "will this work for me", separate paths for designers and
  developers, a troubleshooting table. The toolbox checklist and the tool group list moved to
  `docs/` as their single source of truth; the hard-coded tool count is gone from prose.
- `docs/installing.md` gained a "what you will see before the installer starts" section
  (SmartScreen and UAC) and now documents the log location as primary path plus fallback.
- `docs/client-config.md` owns the `config.json` table (with `DisabledTools` and a working
  `AllowedRoots`) and the full tool list.
- `docs/tools.md` is bilingual — English text, toolbox names in both UI languages — since the
  English README points at it as the canonical coverage list.
- The MCP server names itself `coreldraw_mcp` in `serverInfo.name`, matching the repository and the
  install folder (it was `coreldraw-mcp`).
- **Tool and parameter descriptions say more.** 13 tools had a description under 40 characters
  ("Remove the outline."), and 59 parameters were one to three words ("Top edge."). Coordinates now
  name their unit and their axis, indices say 1-based on the layer, and levels give their range —
  a client's model sees nothing but these strings.
- **The three agent skills ship with the repository** (`skills/`, seven files: a `SKILL.md` each for
  setup, drawing and export, plus four reference files). They were local notes before, so a clone
  got no agent instructions at all. `docs/check-docs.ps1` now fails when a registered tool is
  mentioned by no skill — the check that would have caught four undocumented tools
  (`create_connector`, `create_dimension`, `list_objects`, `set_object_name`).
- **`docs/check-docs.ps1` checks the code, not just the prose.** Three rules were added: every tool
  cited in `docs/tools.md` must be a registered one, every field of `src/CorelMcpAddon/config.json`
  must appear in the `docs/client-config.md` table with its default, and the version in
  `installer/version.txt` must have a CHANGELOG section. The last one is why 1.0.35 finally has an
  entry.
- **The README no longer states how many toolbox items are unreachable.** `docs/tools.md` is the
  single source of truth for coverage, and the number had drifted (it said 22 while the checklist
  listed 21 distinct items — `Rollover` appeared twice, now once, under interactive effects).
- **The self-hosted build workflow is gone.** `ci.yml` had not run a single time: no runner with the
  `coreldraw` label was registered, so `build-test` waited 24 hours for an executor and was
  cancelled, while the README badge stayed red even though the code built and 134 tests passed
  locally. `.github/workflows/docs.yml` is now the only workflow — it runs
  `docs/check-docs.ps1` on pushes to `main` and on pull requests, and the badge reflects it. The
  build and the tests are local steps, as they always effectively were; `CONTRIBUTING.md` says why,
  and the workflow can be restored from git history if a machine with CorelDRAW ever becomes a
  permanent runner.

### Performance

The update removes the per-call cost that dominated a series of edits: every separate MCP call
paid one HTTP round-trip, one JSON-RPC dispatch, one log write and one marshalling hop onto
CorelDRAW's UI thread. `batch` now runs an ordered list of tool calls in one request, on one
UI-thread hop and, by default, in one undo group. `indices` removes the `select_shapes` round trip
from multi-shape operations, and `get_document_state` replaces the three-call document
introspection chain.

Measured against the previous one-call-per-edit workflow (median of 5 runs, CorelDRAW 27,
`create_rectangle` for the batch series):

![What got faster after the update](docs/images/what-got-faster.png)

- Batch of 50 edits: **28.4×** faster (1,367 ms → 48 ms).
- Batch of 100 edits: **22.2×** (2,618 ms → 118 ms).
- Batch of 25 edits: **18.1×** (697 ms → 39 ms).
- Batch of 10 edits: **14.7×** (288 ms → 20 ms).
- Batch of 5 edits: **7.9×** (142 ms → 18 ms).
- `get_document_state` instead of `get_document_info` + `list_layers` + `list_shapes`: **3.5×**
  (94 ms → 27 ms).
- Boolean operations with `indices` instead of `select_shapes` + operation: **1.8×** (66 ms → 38 ms).
- `preview` at 1200 px returned a 50-shape A4 test page in **91 ms** (38 ms render) as one call; the
  same page exported at 300 dpi took **262 ms** and then needed a second call to read the file. A
  repeated preview rendered nothing (`renderMs: 0`) and came from the cache.

### Fixed

- A short burst of concurrent requests no longer meets an immediate `503`: a request now waits up
  to five seconds for a free slot, and only then reports the server busy.
- A tool disabled in the docker panel can no longer be invoked through `batch`; validation rejects
  the whole batch before any edit.
- Documentation stated the log lived in `%LOCALAPPDATA%\CorelMcp\`, which is only the fallback used
  when the add-on folder is not writable.
- Failure messages a client actually sees now say what to do: `404` names `/mcp` and `/health`,
  `401` names `AuthToken`, `405` says POST, an unknown tool says to call `tools/list`, a disabled
  tool points at the **Tools** button.
- `docs/installing.md` said "two ways to deploy" above a table of three.

Published as [v1.0.37](https://github.com/pefedotov/coreldraw_mcp/releases/tag/v1.0.37).

## [1.0.36] - 2026-10-20

### Added

- **The docker's log can be selected and copied as text.** The pane was a `ListBox`, which selects
  whole item lines and hands nothing to the clipboard — awkward when the interesting thing is one
  line in the middle of a request trace. It is now a read-only `TextBox`: drag over any part, press
  Ctrl+C, or right-click for *Copy selection* / *Select all* / *Copy whole log*, plus a **Copy log**
  button for the bug-report case. Lines that arrive while text is selected are held back instead of
  replacing the text (a `TextBox` drops the selection on any change) and the pane says how many are
  waiting; the view also stops following the tail once the user scrolls up.
- **Generated tool catalogue in the skills.** `skills/coreldraw-mcp-drawing/references/tool-catalog.md`
  lists every tool with the arguments a call must carry and the ones it may omit, grouped by job.
  `docs/dump-tools.ps1` snapshots the running server's `tools/list` into `docs/tools-list.json`
  (the schemas are built in C# and cannot be read from the sources), and
  `docs/generate-tool-catalog.ps1` rebuilds the catalogue from that snapshot.
  `docs/check-docs.ps1` fails when a registered tool is missing from the snapshot, when the snapshot
  describes a tool that no longer exists, or when the catalogue on disk was not regenerated.

### Changed

- **The skills no longer restate the tool signatures.** `tool-reference.md` was 63 % argument
  tables that the generated `tool-catalog.md` already carries; it is now the sole owner of the rules
  and traps (selector precedence, the overloaded `index`, the millimetre dimension label, object
  paths) and nothing else. The drawing, export and setup skills lost their second and third copies
  of the same argument and format lists: signatures point at the catalogue, formats at
  `formats.md`, and the `config.json` table lives only in `config-fields.md` inside the skill. About
  8 KB of duplication, removed with no facts lost; `docs/check-docs.ps1` now fails when a skills file
  outside the catalogue grows a `| Tool |` table again, or when a `SKILL.md` passes 2000 words.

### Fixed

- The `delete_guides` description carried a double-encoded em dash, so clients saw `вЂ”` instead of
  a dash.
- A test now asserts that every argument of every tool carries a description — a parameter the
  caller has to guess at is a parameter it passes wrong.

Packaged as 1.0.36 (`dist\CorelMcpAddon-27.msi`, `dist\CorelMcpAddon-27-ru.msi`); not published yet.

## [1.0.35] - 2026-10-19

### Fixed

- **`create_dimension` asks CorelDRAW for the document's unit** instead of passing millimetres.
  `Units.DimensionUnits` maps `cdrUnit` to CorelDRAW's separate dimension-unit enum, and
  `create_dimension` now passes `document.Unit`. Live testing showed 27.x still labels the text in
  millimetres whatever is passed and normalises `Dimension.Linear.Units` back to
  `cdrDimensionUnitMM`, so the drawing skill states that limitation instead of promising units that
  do not arrive; the remaining lever is likely the dimension style in `Document.StyleSheet`.

Published as v1.0.35; the release is now hidden (draft) because 1.0.38 supersedes it.
Versions 1.0.31, 1.0.32 and 1.0.34 were build iterations and were never published.

## [1.0.33] - 2026-10-19

### Security

- **`AllowedRoots` is enforced.** It was documented in the README, `docs/client-config.md` and
  `SECURITY.md` but no code read it, so `open_document`, `save_document_as`, the five export tools,
  `import_image`/`import_svg` and a bitmap pattern path accepted any location the CorelDRAW process
  could reach. A path outside the configured directories is now rejected before CorelDRAW is
  touched. The comparison is lexical: symlinks and junctions inside an allowed root are not
  resolved.
- **A browser page can no longer drive the endpoint.** A request whose `Host` header does not name
  loopback (DNS rebinding) or whose `Origin` is not a loopback page is answered `403`; CORS echoes
  the caller's origin instead of `*`; `POST` with a non-JSON content type is answered `415`.

### Fixed

- **`server_status` reports the version of the build that is running.** `version` was a
  protocol-layer constant (`0.2.0`) frozen at the first draft, while the package was at `1.0.31`;
  the bug-report form asks for exactly that field, so every report quoted a number that identified
  nothing. It is now read from the assembly (`1.0.33`), and `initialize`'s `serverInfo.version`
  follows it.
- **The documented log path matches what an MSI install produces.**
  `%LOCALAPPDATA%\CorelMcp\corelmcp.log` was described as a fallback for the rare read-only add-on
  folder; with the per-machine MSI into `Program Files` it is the only path a non-elevated
  CorelDRAW can write, so it is the one everyone gets. `README.md`, `README.ru.md` and
  `docs/installing.md` now say so instead of implying the in-folder file is the normal case.
  `docs/client-config.md` already had it right.
- **One slow request no longer stalls the endpoint.** Requests are handled on the thread pool
  (four at a time, then `503` + `Retry-After`) instead of on the accept loop, so `GET /health` and
  errors answer while a tool call is waiting for CorelDRAW's UI thread.
- **`MaxBodyBytes` is applied while reading**, not after the whole body is buffered, and compares
  bytes rather than UTF-16 characters; a `Content-Length` over the limit is rejected without
  reading. A `MaxBodyBytes` of `0` or less in `config.json` now falls back to the default instead
  of rejecting every request.
- **A timed-out call is no longer executed later.** When CorelDRAW has not picked up a request
  within `InvokeTimeoutMs`, the queued call is abandoned instead of silently editing the document
  after the client was told it timed out; a call that had already started is logged as such.
- Tool errors keep their type across the COM marshalling boundary: `ToolArgumentException` and
  `McpMethodException` reach their own handlers again instead of arriving as a generic
  `TargetInvocationException`.

## [1.0.29] - 2026-10-17

Initial public release. Versions 1.0.0–1.0.28 were private iterations before publication; they
were never tagged or released.

### Added

- **In-process MCP server** for CorelDRAW Graphics Suite, hosted inside `CorelDRAW.exe` and
  reachable over MCP Streamable HTTP on loopback (`http://127.0.0.1:8765/mcp`).
- **106 tools** covering the CorelDRAW toolbox: documents and pages, layers and guides,
  drawing primitives and curves, text, dimensions and connectors, fill and outline, colour,
  interactive effects, object composition, and export. (106 was the count at that release;
  `tools/list` and `server_status` are authoritative.)
- **Docker panel** (*CorelDRAW MCP Server*) with Start/Stop and a **Tools** button that hides
  tools from `tools/list` live, stored in `config.json` as `DisabledTools`.
- **MSI package** for CorelDRAW 2025 (26) and 2026 (27), with per-version product identity so
  both releases install side by side, automatic version bump, and a `config.json` that
  survives upgrade and uninstall.
- **`addon/` build output** — the ready-to-copy payload for a manual install into
  `Programs64\Addons\CorelMcp`.
- **Documentation**: [`README.md`](README.md) / [`README.ru.md`](README.ru.md),
  [`docs/installing.md`](docs/installing.md),
  [`docs/client-config.md`](docs/client-config.md),
  [`docs/tools.md`](docs/tools.md) (toolbox coverage checklist).

### Security

- The endpoint binds `127.0.0.1` only and is not intended to be exposed. `AuthToken` and
  `AllowedRoots` are available for restricted setups.
