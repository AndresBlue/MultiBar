# Starts a program through Explorer, the way the Start menu does, so it isn't a child of this console:
# it doesn't close with it and, when the console runs inside a packaged app, it sees the real registry and
# %LocalAppData% instead of that app's private copies. A shortcut carries the arguments.
#
#   powershell -ExecutionPolicy Bypass -File scripts\start-detached.ps1 -Path <exe> [-Arguments '--debug']

param(
    [Parameter(Mandatory)] [string]$Path,
    [string]$Arguments = ''
)

$ErrorActionPreference = 'Stop'
$target = (Resolve-Path $Path).Path
$folder = Join-Path (Split-Path $PSScriptRoot -Parent) '.ref'
New-Item -ItemType Directory -Force $folder | Out-Null

$shortcut = Join-Path $folder 'start-detached.lnk'
$link = (New-Object -ComObject WScript.Shell).CreateShortcut($shortcut)
$link.TargetPath = $target
$link.Arguments = $Arguments
$link.WorkingDirectory = Split-Path $target -Parent
$link.Save()

Start-Process explorer.exe "`"$shortcut`""
