#!/usr/bin/env bash
set -euo pipefail

if [[ $# -lt 1 || $# -gt 2 ]]; then
    printf 'Usage: bash scripts/build.sh <Vagrus game directory> [source commit]\n' >&2
    exit 2
fi

game="$(cd -- "$1" && pwd -P)"
source="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd -P)"
revision="${2:-}"
if [[ -z "$revision" && -e "$source/.git" ]]; then
    revision="$(git -C "$source" rev-parse HEAD)"
elif [[ -z "$revision" && -f "$source/../SOURCE.txt" ]]; then
    revision="$(sed -nE 's|^Source commit: .*/commit/([0-9a-f]{40}|[0-9a-f]{64})\r?$|\1|p' "$source/../SOURCE.txt")"
fi
cd -- "$source"
dotnet build src/Quaestor/Quaestor.csproj -c Release -t:PackageMod "-p:VagrusGameDir=$game" "-p:SourceRevisionId=$revision"
