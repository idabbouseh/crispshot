#!/usr/bin/env bash
# Build the Windows exe and run the Core unit tests. Works on Linux (cross-build) and in CI.
# Usage: ./build.sh [all|build|test]      Output: .artifacts/bin/CrispShot/release/CrispShot.exe
set -euo pipefail
cd "$(dirname "$0")"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
if ! command -v dotnet >/dev/null 2>&1; then bash tools/setup-linux-dotnet.sh; fi
ART="$PWD/.artifacts"
mode="${1:-all}"
if [ "$mode" != "test" ]; then
  dotnet build src/CrispShot/CrispShot.csproj -c Release --artifacts-path "$ART" -v q --tl:off
fi
if [ "$mode" != "test" ] && command -v python3 >/dev/null 2>&1; then
  python3 tools/check-xaml-resources.py
fi
if [ "$mode" != "build" ]; then
  CRISPSHOT_EXE="$ART/bin/CrispShot/release/CrispShot.exe" \
    dotnet test tests/CrispShot.Core.Tests/CrispShot.Core.Tests.csproj -c Release --artifacts-path "$ART" -v q --tl:off
fi
