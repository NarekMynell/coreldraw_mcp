<#
.SYNOPSIS
  Builds skills/coreldraw-mcp-drawing/references/tool-catalog.md from docs/tools-list.json.

.DESCRIPTION
  The catalogue is the agent's map of the server: every tool, the arguments a call must carry and
  the ones it may carry. It is generated, never edited by hand - a hand-written table over a
  hundred tools goes stale in the first week.

  Rebuild it after docs/dump-tools.ps1:
    .\docs\generate-tool-catalog.ps1

  docs/check-docs.ps1 calls Get-ToolCatalogText itself and fails when the file on disk differs,
  so a tool added, renamed or given a new required argument cannot leave the skills behind.

  This file is deliberately ASCII-only: Windows PowerShell 5.1 reads a BOM-less script as ANSI.
#>
[CmdletBinding()]
param(
    [string]$Path
)

$ErrorActionPreference = 'Stop'
$utf8 = New-Object System.Text.UTF8Encoding($false)

$repoRoot = Split-Path -Parent $PSScriptRoot
$sourcePath = Join-Path $repoRoot 'docs\tools-list.json'
if (-not $Path) {
    $Path = Join-Path $repoRoot 'skills\coreldraw-mcp-drawing\references\tool-catalog.md'
}

# Em dash and "no value" marker, kept out of the source literals so the script stays ASCII.
$dash = [string][char]0x2014

# Reading order is by job, not alphabetically: an agent looking for "how do I change the fill"
# should not have to scan the whole list. Anything not named here lands in "Uncategorised", which
# docs/check-docs.ps1 reports as a problem - a new tool must be placed deliberately.
$groups = @(
    @{ Title = 'Documents and pages'; Tools = @(
        'create_document', 'open_document', 'save_document', 'save_document_as', 'close_document',
        'list_documents', 'get_document_info', 'get_document_state', 'get_pages', 'add_page',
        'set_active_page', 'set_page_size', 'set_page_orientation', 'set_document_unit') },
    @{ Title = 'Batch'; Tools = @('batch') },
    @{ Title = 'Drawing primitives, curves and imports'; Tools = @(
        'create_rectangle', 'create_ellipse', 'create_line', 'create_polygon', 'create_star',
        'create_spiral', 'create_graph_paper', 'create_curve', 'create_connector',
        'create_dimension', 'import_image', 'import_svg', 'list_shapes', 'get_shape_info',
        'delete_shape') },
    @{ Title = 'Text'; Tools = @(
        'create_text', 'create_paragraph_text', 'get_text', 'replace_text',
        'convert_text_to_curves', 'convert_text_type', 'fit_text_to_path', 'place_text_inside') },
    @{ Title = 'Fill, outline, colour and transparency'; Tools = @(
        'set_fill_color', 'set_fill_none', 'set_fill_gradient', 'set_fill_pattern',
        'set_fill_texture', 'set_fill_postscript', 'set_outline_color', 'set_outline_width',
        'set_outline_none', 'list_arrowheads', 'set_outline_arrow',
        'set_transparency', 'clear_transparency', 'get_shape_color') },
    @{ Title = 'Transform and edit'; Tools = @(
        'set_shape_position', 'set_shape_size', 'scale_shape', 'move_shape', 'rotate_shape',
        'skew_shape', 'duplicate_shape', 'clone_shape', 'order_shape', 'align_shapes',
        'copy_properties', 'set_locked', 'fillet_shape', 'chamfer_shape', 'scallop_shape') },
    @{ Title = 'Selection, boolean and grouping'; Tools = @(
        'select_shapes', 'clear_selection', 'get_selection', 'group_shapes', 'ungroup_shapes',
        'combine_shapes', 'break_apart_shapes', 'weld_shapes', 'trim_shapes',
        'intersect_shapes', 'move_shapes_to_layer') },
    @{ Title = 'Effects'; Tools = @(
        'blend_shapes', 'contour_shape', 'drop_shadow', 'envelope_shape', 'extrude_shape',
        'lens_shape', 'distort_shape', 'adjust_color', 'clear_effect', 'flatten_effects',
        'separate_shape') },
    @{ Title = 'Symbols and PowerClip'; Tools = @(
        'convert_to_symbol', 'revert_symbol_to_shapes', 'place_in_powerclip',
        'extract_powerclip') },
    @{ Title = 'Objects, names and groups'; Tools = @('list_objects', 'set_object_name') },
    @{ Title = 'Layers, guides, grid and view'; Tools = @(
        'create_layer', 'set_active_layer', 'list_layers', 'delete_layer', 'set_layer',
        'add_guide', 'list_guides', 'delete_guides', 'set_grid', 'set_zoom') },
    @{ Title = 'Export and preview'; Tools = @(
        'export', 'export_pdf', 'export_png', 'export_svg', 'export_dxf', 'preview') },
    @{ Title = 'Server'; Tools = @('server_status', 'server_log') }
)

# A markdown table cell cannot hold a pipe or a line break.
function ConvertTo-Cell([string]$value) {
    if ($null -eq $value) { return '' }
    return (($value -replace '\|', '\|') -replace "`r?`n", ' ').Trim()
}

function Format-ArgumentList($names) {
    $list = @($names | Where-Object { $_ })
    if ($list.Count -eq 0) { return $null }
    return (@($list | ForEach-Object { '`' + $_ + '`' }) -join ', ')
}

function Get-ToolRow($tool) {
    $required = Format-ArgumentList $tool.required
    if (-not $required) { $required = $dash }

    $optional = @()
    if ($tool.selector) { $optional += 'selector' }
    $optionalList = Format-ArgumentList $tool.optional
    if ($optionalList) { $optional += $optionalList }
    if ($optional.Count -eq 0) { $optionalText = $dash } else { $optionalText = $optional -join ', ' }

    return '| `' + $tool.name + '` | ' + $required + ' | ' + $optionalText + ' | ' +
        (ConvertTo-Cell $tool.description) + ' |'
}

function Get-ToolCatalogText($document) {
    $tools = @($document.tools)
    $lines = New-Object System.Collections.Generic.List[string]

    $lines.Add('# Tool catalogue ' + $dash + ' every tool and the arguments it takes')
    $lines.Add('')
    $lines.Add('Generated from `tools/list` by `docs/generate-tool-catalog.ps1`; do not edit by hand.')
    $lines.Add('Rebuild with `docs/dump-tools.ps1`, then `docs/generate-tool-catalog.ps1`, after any tool change.')
    $lines.Add('')
    $lines.Add('**Must pass** is the `required` list of the tool schema: a call without one of these arguments')
    $lines.Add('is rejected. **Optional** arguments may all be omitted; the tool has a default for each.')
    $lines.Add('`selector` in the Optional column stands for the shape selector described below.')
    $lines.Add('A dash (`' + $dash + '`) in Must pass means the tool needs no named argument at all: it creates')
    $lines.Add('something from nothing, acts on the current selection, or only reads state.')
    $lines.Add('')
    $lines.Add('This file answers *what do I have to pass*. The rules that decide *whether the result is')
    $lines.Add('right* ' + $dash + ' units, moving indices, which tools work on the selection, the traps ' + $dash + '')
    $lines.Add('are in `tool-reference.md`, and the working order is in `../SKILL.md`.')
    $lines.Add('')
    $lines.Add('## The selector')
    $lines.Add('')
    $selector = (@($document.selectorArguments | ForEach-Object { '`' + $_ + '`' }) -join ', ')
    $lines.Add('Tools marked `selector` accept the same optional arguments: ' + $selector + '.')
    $lines.Add('`indices` is an explicit list of 1-based indices in the target container and wins over')
    $lines.Add('`index`, `name`, `type` and `all`; without `indices`, `index` wins over the filters. `name`,')
    $lines.Add('`type` and `all` filter inside `group`, else inside `layer`, else in the active layer; with')
    $lines.Add('none of them the tool uses the current CorelDRAW selection. `layer` and `group` on their own')
    $lines.Add('select nothing. For `preview`, the selector is only meaningful with `range:"selection"`; the')
    $lines.Add('default `range:"page"` renders the whole active page.')
    $lines.Add('')

    $placed = @()
    foreach ($group in $groups) {
        $members = @($tools | Where-Object { $group.Tools -contains $_.name } |
            Sort-Object -Property { [array]::IndexOf($group.Tools, $_.name) })
        if ($members.Count -eq 0) { continue }
        $placed += $members.name

        $lines.Add('## ' + $group.Title)
        $lines.Add('')
        $lines.Add('| Tool | Must pass | Optional | What it does |')
        $lines.Add('|---|---|---|---|')
        foreach ($tool in $members) { $lines.Add((Get-ToolRow $tool)) }
        $lines.Add('')
    }

    $unplaced = @($tools | Where-Object { $placed -notcontains $_.name })
    if ($unplaced.Count -gt 0) {
        $lines.Add('## Uncategorised')
        $lines.Add('')
        $lines.Add('| Tool | Must pass | Optional | What it does |')
        $lines.Add('|---|---|---|---|')
        foreach ($tool in $unplaced) { $lines.Add((Get-ToolRow $tool)) }
        $lines.Add('')
    }

    return ($lines -join "`n") + "`n"
}

# Only write the file when the script is executed, not when a checker dot-sources it for the
# function.
if ($MyInvocation.InvocationName -ne '.') {
    if (-not (Test-Path $sourcePath)) { throw "Missing $sourcePath - run docs/dump-tools.ps1 first." }
    $document = [System.IO.File]::ReadAllText($sourcePath, $utf8) | ConvertFrom-Json
    $text = Get-ToolCatalogText $document
    [System.IO.File]::WriteAllText($Path, $text, $utf8)
    Write-Host "wrote $Path ($(@($document.tools).Count) tools)" -ForegroundColor Green
}
