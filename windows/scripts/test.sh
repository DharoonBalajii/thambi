#!/usr/bin/env bash
# Builds everything that builds on any OS (Core, Services, the Windows platform layer, the tests)
# and runs the unit tests. No network calls, no API spend. The WinUI app builds only on Windows.
set -euo pipefail
cd "$(dirname "$0")/.."
dotnet build Thambi.Portable.slnf -c Debug -nologo -v quiet
dotnet test Thambi.Portable.slnf -c Debug --no-build -nologo -v quiet
