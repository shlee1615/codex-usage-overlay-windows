[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$source = Join-Path $root 'CodexUsageOverlay.cs'
$output = Join-Path $root 'CodexUsageOverlay.exe'
$manifest = Join-Path $root 'app.manifest'
$compiler = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'

if (-not (Test-Path -LiteralPath $compiler)) {
    $compiler = Join-Path $env:SystemRoot 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
}
if (-not (Test-Path -LiteralPath $compiler)) {
    throw 'Windows .NET Framework C# compiler was not found.'
}

& $compiler /nologo /target:winexe /optimize+ /platform:anycpu `
    /win32manifest:"$manifest" `
    /out:"$output" `
    /reference:System.dll `
    /reference:System.Core.dll `
    /reference:System.Drawing.dll `
    /reference:System.Web.Extensions.dll `
    /reference:System.Windows.Forms.dll `
    "$source"

if ($LASTEXITCODE -ne 0) { throw "Build failed with exit code $LASTEXITCODE." }

Get-Item -LiteralPath $output | Select-Object FullName, Length, LastWriteTime
