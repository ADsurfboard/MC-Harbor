#!/usr/bin/env bash
set -euo pipefail
repo_dir="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$repo_dir"
dep_args=()
for arg in "$@"; do if [[ "$arg" == "--appimage" ]]; then dep_args+=(--with-appimage-tool); fi; done
python3 tools/setup-linux-deps.py "${dep_args[@]}"
if [[ -d voice-assets/jds-ui-free || -n "${JDS_MP3_DIR:-}${JDS_WAV_DIR:-}" ]]; then
  python3 tools/make-soundbank.py
fi
python3 tools/build-backend-common.py
dotnet restore linux/MCHarbor.Linux/MCHarbor.Linux.csproj -r linux-x64 --locked-mode --configfile NuGet.Config
dotnet publish linux/MCHarbor.Linux/MCHarbor.Linux.csproj -c Release -r linux-x64 --self-contained true --no-restore -p:DebugType=None -p:DebugSymbols=false -o build/MC-Harbor-Linux-x64
python3 tools/package-linux.py --directory build/MC-Harbor-Linux-x64 "$@"
