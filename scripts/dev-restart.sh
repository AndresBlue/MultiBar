#!/usr/bin/env bash
# Closes the running MultiBar, rebuilds it and starts it again with debug logging (development helper).
set -e
cd "$(dirname "$0")/.."
EXE=src/MultiBar/bin/Debug/net10.0-windows10.0.22621.0/MultiBar.exe
DOTNET="/c/Program Files/dotnet/dotnet.exe"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1

if tasklist //FI "IMAGENAME eq MultiBar.exe" | grep -q MultiBar.exe; then
  "$EXE" --exit || true
  for _ in $(seq 1 20); do
    tasklist //FI "IMAGENAME eq MultiBar.exe" | grep -q MultiBar.exe || break
    sleep 0.5
  done
fi

"$DOTNET" build src/MultiBar/MultiBar.csproj -c Debug 2>&1 | grep -E " error |Errores" | sed 's/\[E:.*//' | sort -u
("$EXE" --debug &)
sleep 4
tasklist //FI "IMAGENAME eq MultiBar.exe" | tail -1
