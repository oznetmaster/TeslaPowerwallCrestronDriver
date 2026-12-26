# Copyright (c) 2026 Neil Colvin. MIT with Commons Clause; see LICENSE.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$ToolDirectory)

$ErrorActionPreference = 'Stop'
$version = '1.37.0'
$asset = 'CrestronHomeDevTools.Console-win-x64.zip'
$expected = '9BCD7ECA3C0AB949DAFBAB4F181ED224C76E9A96B5422E5F094E9FF4721232CC'
$archive = Join-Path $ToolDirectory $asset
$console = Join-Path $ToolDirectory 'console/CrestronHomeDevTools.Console.exe'
New-Item -ItemType Directory -Force $ToolDirectory | Out-Null

if (-not (Test-Path -LiteralPath $archive)) {
    Invoke-WebRequest "https://github.com/oznetmaster/CrestronHomeDevTools/releases/download/v$version/$asset" -OutFile $archive
}
if ((Get-FileHash -LiteralPath $archive).Hash -cne $expected) {
    throw 'The pinned DevTools console archive did not match its published digest.'
}
if (-not (Test-Path -LiteralPath $console)) {
    Expand-Archive -LiteralPath $archive -DestinationPath (Join-Path $ToolDirectory 'console') -ErrorAction Stop
}
if (-not (Test-Path -LiteralPath $console)) {
    throw 'The pinned DevTools console archive did not contain the expected executable.'
}
