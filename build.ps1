[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$frameworkDirectories = @(
    (Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319')
    (Join-Path $env:windir 'Microsoft.NET\Framework\v4.0.30319')
)
$framework = $frameworkDirectories | Where-Object {
    Test-Path -LiteralPath (Join-Path $_ 'csc.exe') -PathType Leaf
} | Select-Object -First 1

if (-not $framework) {
    throw 'The .NET Framework 4.x C# compiler was not found.'
}

$files = @(
    'Program.cs'
    'AppController.cs'
    'HotkeyWindow.cs'
    'MainForm.cs'
    'NativeWindows.cs'
    'Preferences.cs'
    'TrayIconController.cs'
)
$sources = foreach ($file in $files) {
    Join-Path $PSScriptRoot $file
}

$assemblyNames = @(
    'mscorlib.dll'
    'System.dll'
    'System.Core.dll'
    'System.Drawing.dll'
    'System.Windows.Forms.dll'
    'System.Xml.dll'
)
$references = foreach ($assembly in $assemblyNames) {
    '/reference:' + (Join-Path $framework $assembly)
}

$dist = Join-Path $PSScriptRoot 'dist'
$output = Join-Path $dist 'HIDEEE.exe'
$icon = Join-Path $PSScriptRoot 'app.ico'
$manifest = Join-Path $PSScriptRoot 'app.manifest'
New-Item -ItemType Directory -Path $dist -Force | Out-Null

$compiler = Join-Path $framework 'csc.exe'
$compilerOptions = @(
    '/nologo'
    '/noconfig'
    '/nostdlib+'
    '/target:winexe'
    '/platform:anycpu'
    '/langversion:5'
    '/codepage:65001'
    '/optimize+'
    '/warnaserror+'
    "/win32icon:$icon"
    "/win32manifest:$manifest"
    "/out:$output"
)

& $compiler @compilerOptions @references @sources
if ($LASTEXITCODE -ne 0) {
    throw "C# compilation failed with exit code $LASTEXITCODE."
}

Write-Output "Built $output"
