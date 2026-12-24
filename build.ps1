<#
.SYNOPSIS
    Builds coreldraw-mcp.exe on this PC, for the CorelDRAW installed here.

.DESCRIPTION
    Corel's interop assembly may not be shipped with other software, and it changes with every version of CorelDRAW,
    so the server is built where it runs. That needs nothing installed beforehand and no administrator: the compiler
    is Microsoft's own, fetched once from nuget.org at a pinned version and checked against its hash.

    Exit codes: 0 built, 2 no CorelDRAW found, 1 anything else. The last line of the output is the program's path.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File build.ps1

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File build.ps1 -Output C:\Tools\coreldraw-mcp -CorelVersion 27
#>
[CmdletBinding()]
param(
    # Where the server goes (dist\coreldraw-mcp beside this script when left out). What lies there is replaced.
    [string] $Output = '',
    # CorelDRAW's major version (25 = 2024, 26 = 2025, 27 = 2026); the newest installed when left out.
    [int] $CorelVersion = 0,
    # Where compilers are kept between builds.
    [string] $Compilers = (Join-Path $env:LOCALAPPDATA 'CorelMcp\compiler'),
    # The commit the sources are from, for the version the server tells.
    [string] $Commit = ''
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue' # Windows PowerShell downloads many times slower while it draws a bar
Set-StrictMode -Version 2
trap {
    [Console]::Error.WriteLine($_.Exception.Message)
    exit 1
}

# The one compiler this builds with. A new version is a change of both lines and of the csproj's.
$toolset = '5.13.0'
$toolsetHash = '972D6829F790377DE74906976FCCB1B4BC360C14EA450C0EFF8C72D4E0398A6C'

# Here and not as the parameter's default: Windows PowerShell has no $PSScriptRoot there yet when run with -File.
if (-not $Output) { $Output = Join-Path $PSScriptRoot 'dist\coreldraw-mcp' }
$host_ = Join-Path $PSScriptRoot 'src\CorelMcpHost'
[xml] $project = Get-Content (Join-Path $host_ 'CorelMcpHost.csproj') -Raw

function Find-CorelDraw([int] $wanted) {
    $classes = [Microsoft.Win32.Registry]::ClassesRoot
    $found = foreach ($name in $classes.GetSubKeyNames()) {
        if ($name -notmatch '^CorelDRAW\.Application\.(\d+)$') { continue }
        $major = [int] $Matches[1]
        if ($wanted -and $major -ne $wanted) { continue }
        $class = $classes.OpenSubKey("$name\CLSID")
        if (-not $class) { continue }
        $server = $classes.OpenSubKey("CLSID\$($class.GetValue($null))\LocalServer32")
        if (-not $server) { continue }
        if ([string] $server.GetValue($null) -notmatch '^\s*"?(.+?\.exe)') { continue }
        $interop = Join-Path (Split-Path $Matches[1]) 'Assemblies\Corel.Interop.VGCore.dll'
        if (Test-Path -LiteralPath $interop) { [pscustomobject] @{ Major = $major; Interop = $interop } }
    }
    $found | Sort-Object Major -Descending | Select-Object -First 1
}

function Get-Compiler {
    $folder = Join-Path $Compilers $toolset
    if (Test-Path -LiteralPath (Join-Path $folder 'csc.exe')) { return $folder }

    [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor 3072 # TLS 1.2
    $id = 'microsoft.net.compilers.toolset'
    $url = "https://api.nuget.org/v3-flatcontainer/$id/$toolset/$id.$toolset.nupkg"
    $fresh = "$folder.$PID"
    New-Item -ItemType Directory -Force $fresh | Out-Null
    try {
        $package = Join-Path $fresh 'package.zip'
        Write-Host "Fetching the C# compiler $toolset (22 MB)"
        Invoke-WebRequest $url -OutFile $package -UseBasicParsing
        $hash = (Get-FileHash -LiteralPath $package -Algorithm SHA256).Hash
        if ($hash -ne $toolsetHash) { throw "The compiler from $url is not the one this was written with: $hash" }

        # Of the package only what compiles C#, and runs C# inside the server.
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        $archive = [IO.Compression.ZipFile]::OpenRead($package)
        try {
            foreach ($entry in $archive.Entries) {
                if ($entry.FullName -match
                    '^tasks/net472/(csc\.exe(\.config)?|Microsoft\.CodeAnalysis(\.CSharp)?\.dll|System\.[\w.]+\.dll)$') {
                    [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, (Join-Path $fresh $entry.Name))
                }
            }
        }
        finally { $archive.Dispose() }
        Remove-Item -LiteralPath $package
        if (-not (Test-Path -LiteralPath $folder)) { Rename-Item -LiteralPath $fresh $toolset }
    }
    finally {
        if (Test-Path -LiteralPath $fresh) { Remove-Item -LiteralPath $fresh -Recurse -Force }
    }
    $folder
}

function Get-Sources {
    # What the csproj compiles: its own folder, and the engine without what it excludes.
    $compile = $project.SelectSingleNode('//Compile[@Include]')
    $left = @($compile.Exclude -split ';') + 'bin\**' + 'obj\**' |
        ForEach-Object { [IO.Path]::GetFullPath((Join-Path $host_ ($_ -replace '\*\*$', '_'))) -replace '_$', '*' }
    foreach ($folder in $host_, (Join-Path $host_ ($compile.Include -replace '\\\*\*.*$', ''))) {
        foreach ($file in [IO.Directory]::GetFiles([IO.Path]::GetFullPath($folder), '*.cs', 'AllDirectories')) {
            if (-not ($left | Where-Object { $file -like $_ })) { $file }
        }
    }
}

$corel = Find-CorelDraw $CorelVersion
if (-not $corel) {
    $which = if ($CorelVersion) { "CorelDRAW $CorelVersion is" } else { 'CorelDRAW is' }
    [Console]::Error.WriteLine("$which not installed on this PC, or Windows does not know it: open it once by hand.")
    exit 2
}
$used = $project.SelectSingleNode("//PackageReference[@Include='Microsoft.CodeAnalysis.CSharp']").Version
if ($used -ne $toolset) { throw "CorelMcpHost.csproj is written for the compiler $used, build.ps1 for $toolset." }

$compiler = Get-Compiler
$version = (Get-Content (Join-Path $PSScriptRoot 'installer\version.txt') -TotalCount 1).Trim()
$told = if ($Commit) { "$version+$Commit" } else { $version }

$Output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Output)
$fresh = "$Output.$PID"
New-Item -ItemType Directory -Force $fresh | Out-Null
try {
    $about = Join-Path $fresh 'AssemblyInfo.cs'
    [IO.File]::WriteAllText($about, @"
[assembly: System.Reflection.AssemblyTitle("coreldraw-mcp")]
[assembly: System.Reflection.AssemblyProduct("CorelDRAW MCP server")]
[assembly: System.Reflection.AssemblyVersion("$version.0")]
[assembly: System.Reflection.AssemblyInformationalVersion("$told")]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]
"@)

    $framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
    $references = @(
        'mscorlib', 'netstandard', 'System', 'System.Core', 'System.Drawing', 'System.IO.Compression', 'System.Numerics',
        'System.Runtime.Serialization', 'System.Windows.Forms', 'System.Xml', 'System.Xml.Linq', 'Microsoft.CSharp' |
            ForEach-Object { Join-Path $framework "$_.dll" }
        Join-Path $compiler 'Microsoft.CodeAnalysis.dll'
        Join-Path $compiler 'Microsoft.CodeAnalysis.CSharp.dll'
        Join-Path $compiler 'System.Collections.Immutable.dll'
        $corel.Interop
    )
    $program = Join-Path $fresh 'coreldraw-mcp.exe'
    $arguments = Join-Path $fresh 'arguments.rsp'
    [IO.File]::WriteAllLines($arguments, [string[]] (@(
        '/nologo', '/nostdlib+', '/target:exe', '/platform:x64', '/optimize+', '/debug-', '/deterministic+',
        '/langversion:latest', '/utf8output', '/preferreduilang:en-US', "/out:`"$program`""
    ) + ($references | ForEach-Object { "/reference:`"$_`"" }) + ((@(Get-Sources) + $about) | ForEach-Object { "`"$_`"" })))

    Write-Host "Building coreldraw-mcp $told for CorelDRAW $($corel.Major)"
    [Console]::OutputEncoding = New-Object Text.UTF8Encoding $false
    $said = & (Join-Path $compiler 'csc.exe') /noconfig "@$arguments"
    if ($LASTEXITCODE -ne 0) {
        $said = ($said | Select-Object -First 20) -join "`n"
        throw "The compiler refused the sources:`n" + $said.Replace("$PSScriptRoot\", '')
    }
    Remove-Item -LiteralPath $arguments, $about

    # The server compiles code itself: it takes the compiler's libraries with it, and their binding redirects.
    Get-ChildItem -LiteralPath $compiler -Filter *.dll | Copy-Item -Destination $fresh
    $config = [IO.File]::ReadAllText((Join-Path $compiler 'csc.exe.config'))
    $config = $config -replace 'gcServer enabled="true"', 'gcServer enabled="false"' `
        -replace 'gcConcurrent enabled="false"', 'gcConcurrent enabled="true"' `
        -replace 'Version=v4\.7\.2', 'Version=v4.8'
    [IO.File]::WriteAllText("$program.config", $config)

    $said = & $program --version
    if ($LASTEXITCODE -ne 0 -or $said -ne $told) { throw "The server was built but does not run: $said" }

    if (Test-Path -LiteralPath $Output) { Remove-Item -LiteralPath $Output -Recurse -Force }
    Rename-Item -LiteralPath $fresh (Split-Path $Output -Leaf)
}
finally {
    if (Test-Path -LiteralPath $fresh) { Remove-Item -LiteralPath $fresh -Recurse -Force }
}
Join-Path $Output 'coreldraw-mcp.exe'
