#!/usr/bin/env bash
set -euo pipefail
repo_dir="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$repo_dir"
runtime_id="${1:-linux-x64}"
case "$runtime_id" in
  linux-x64|win-x64|osx-arm64|osx-x64) ;;
  *) echo 'Supported runtime IDs: linux-x64, win-x64, osx-arm64, osx-x64.' >&2; exit 2 ;;
esac
python3 scripts/prepare-frame.py
npm --prefix src/Dispatch.Web ci --no-audit --no-fund
npm --prefix src/Dispatch.Web run build
dotnet publish src/Dispatch.Api/Dispatch.Api.csproj -c Release -r "$runtime_id" \
  -p:DispatchStandalone=true -o "artifacts/$runtime_id"
echo "DISPATCH is ready in artifacts/$runtime_id. Start Dispatch (or DispatchDesktop.exe) to open the app."
