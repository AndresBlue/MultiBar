# Installs (or updates) MultiBar for the current user:
#   - publishes a self-contained Release build to %LocalAppData%\Programs\MultiBar
#   - adds a Start menu shortcut (MultiBar registers itself to start with Windows when it runs)
#   - starts it through Explorer, like any app the user opens
#
#   powershell -ExecutionPolicy Bypass -File scripts\install.ps1 [-NoStart]

param([switch]$NoStart)

$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$target = Join-Path $env:LOCALAPPDATA 'Programs\MultiBar'
$exe = Join-Path $target 'MultiBar.exe'
$shortcut = Join-Path ([Environment]::GetFolderPath('Programs')) 'MultiBar.lnk'

# Its files can't be replaced while MultiBar runs (the installed copy or a development build)
$running = @(Get-Process MultiBar -ErrorAction SilentlyContinue)
if ($running.Count -gt 0) {
    Write-Host 'Closing MultiBar...'
    Start-Process -FilePath $running[0].Path -ArgumentList '--exit' -Wait
    foreach ($i in 1..30) {
        if (-not (Get-Process MultiBar -ErrorAction SilentlyContinue)) { break }
        Start-Sleep -Milliseconds 500
    }
    Get-Process MultiBar -ErrorAction SilentlyContinue | Stop-Process -Force
}

Write-Host "Publishing to $target..."
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
& dotnet publish (Join-Path $repo 'src\MultiBar\MultiBar.csproj') -c Release -r win-x64 --self-contained true -o $target --nologo -v quiet
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE" }

$link = (New-Object -ComObject WScript.Shell).CreateShortcut($shortcut)
$link.TargetPath = $exe
$link.WorkingDirectory = $target
$link.Description = 'Barra de tareas para los monitores secundarios'
$link.Save()

if (-not $NoStart) {
    # Through Explorer, so MultiBar isn't a child of this console and doesn't close with it
    Start-Process explorer.exe "`"$shortcut`""
}

Write-Host "MultiBar installed in $target"
