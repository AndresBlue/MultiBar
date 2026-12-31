# Builds the installer and a portable zip in artifacts\. Needs the .NET 10 SDK and Inno Setup 6.
# The version is the one in Directory.Build.props.
#
#   powershell -ExecutionPolicy Bypass -File scripts\package.ps1

$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$artifacts = Join-Path $repo 'artifacts'
$app = Join-Path $artifacts 'MultiBar'
$iscc = "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe" |
    Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 is missing: winget install JRSoftware.InnoSetup' }

if (Test-Path $app) { Remove-Item $app -Recurse -Force }
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
& dotnet publish (Join-Path $repo 'src\MultiBar\MultiBar.csproj') -c Release -r win-x64 --self-contained true -o $app --nologo -v quiet
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE" }

# The licenses of everything inside, .NET included
Copy-Item (Join-Path $repo 'LICENSE'), (Join-Path $repo 'NOTICE') $app
$dotnet = Split-Path (Get-Command dotnet).Source -Parent
Copy-Item (Join-Path $dotnet 'LICENSE.txt') (Join-Path $app 'dotnet-LICENSE.txt')
Copy-Item (Join-Path $dotnet 'ThirdPartyNotices.txt') (Join-Path $app 'dotnet-ThirdPartyNotices.txt')

$version = ([version](Get-Item (Join-Path $app 'MultiBar.exe')).VersionInfo.FileVersion).ToString(3)
& $iscc /Q "/DVersion=$version" (Join-Path $PSScriptRoot 'MultiBar.iss')
if ($LASTEXITCODE -ne 0) { throw "Inno Setup failed with exit code $LASTEXITCODE" }
Compress-Archive $app (Join-Path $artifacts "MultiBar-$version-portable.zip") -Force
Get-ChildItem $artifacts -File
