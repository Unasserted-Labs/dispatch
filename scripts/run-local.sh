#!/usr/bin/env bash
set -euo pipefail
repo_dir="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$repo_dir"
python3 scripts/prepare-frame.py
npm --prefix src/Dispatch.Web ci --no-audit --no-fund
npm --prefix src/Dispatch.Web run build
# Development loads optional .NET user secrets; no credentials are checked in.
export ASPNETCORE_ENVIRONMENT="${ASPNETCORE_ENVIRONMENT:-Development}"
dotnet run --project src/Dispatch.Api/Dispatch.Api.csproj -c Release -p:DispatchEmbedUi=true -- "$@"
