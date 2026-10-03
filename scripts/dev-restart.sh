#!/usr/bin/env bash
# Closes the running MultiBar (installed or development build), rebuilds the Debug build and starts it with
# debug logging (development helper). Run scripts/install.ps1 afterwards to go back to the installed build.
set -e
cd "$(dirname "$0")/.."
EXE=src/MultiBar/bin/Debug/net10.0-windows10.0.22621.0/MultiBar.exe
DOTNET="/c/Program Files/dotnet/dotnet.exe"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1

running() { tasklist //FI "IMAGENAME eq MultiBar.exe" | grep -q MultiBar.exe; }

if running; then
  # Any MultiBar.exe can ask the running one to exit
  CURRENT=$(powershell -NoProfile -Command "(Get-Process MultiBar | Select-Object -First 1).Path")
  "$CURRENT" --exit || true
  for _ in $(seq 1 20); do
    running || break
    sleep 0.5
  done
fi

"$DOTNET" build src/MultiBar/MultiBar.csproj -c Debug 2>&1 | grep -E " error |Errores" | sed 's/\[E:.*//' | sort -u

# Through Explorer, not as a child of this shell: it uses the same settings and logs as the installed copy
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/start-detached.ps1 -Path "$EXE" -Arguments "--debug"
sleep 4
tasklist //FI "IMAGENAME eq MultiBar.exe" | tail -2
