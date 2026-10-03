# Removes what scripts\install.ps1 set up for the current user. Settings in %LocalAppData%\MultiBar are kept.
# To get Windows' own secondary taskbars back, use "Restaurar barras nativas y salir" in MultiBar's settings first.
#
#   powershell -ExecutionPolicy Bypass -File scripts\uninstall.ps1

$ErrorActionPreference = 'Stop'
$target = Join-Path $env:LOCALAPPDATA 'Programs\MultiBar'
$exe = Join-Path $target 'MultiBar.exe'
$shortcut = Join-Path ([Environment]::GetFolderPath('Programs')) 'MultiBar.lnk'

if ((Get-Process MultiBar -ErrorAction SilentlyContinue) -and (Test-Path $exe)) {
    Start-Process -FilePath $exe -ArgumentList '--exit' -Wait
    foreach ($i in 1..30) {
        if (-not (Get-Process MultiBar -ErrorAction SilentlyContinue)) { break }
        Start-Sleep -Milliseconds 500
    }
}

Remove-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'MultiBar' -ErrorAction SilentlyContinue
Remove-Item $shortcut -ErrorAction SilentlyContinue
if (Test-Path $target) { Remove-Item $target -Recurse -Force }

Write-Host 'MultiBar uninstalled'
