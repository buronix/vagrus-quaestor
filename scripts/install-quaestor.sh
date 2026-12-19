#!/usr/bin/env bash
set -euo pipefail

if [[ $# -ne 1 ]]; then
    printf 'Usage: bash install-quaestor.sh <Vagrus game directory>\n' >&2
    exit 2
fi

game="$(cd -- "$1" && pwd -P)"
package="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd -P)"
plugin='BepInEx/plugins/VagrusQuaestor'
menu='Mods/VagrusQuaestor'
if command -v pgrep >/dev/null && pgrep -f '[V]agrus.exe' >/dev/null; then
    printf 'Close Vagrus before installing Quaestor.\n' >&2
    exit 1
fi
if [[ ! -f "$game/Vagrus.exe" || ! -f "$game/BepInEx/core/BepInEx.Unity.IL2CPP.dll" ]]; then
    printf 'Install BepInEx 6 for Unity IL2CPP in the Windows build of Vagrus first.\n' >&2
    exit 1
fi
if [[ ! -f "$package/$plugin/VagrusQuaestor.dll" || ! -f "$package/$menu/mcm.json" ]]; then
    printf 'Run this script from the extracted Quaestor release.\n' >&2
    exit 1
fi
if [[ "$package" != "$game" ]]; then
    mkdir -p -- "$game/$plugin" "$game/$menu"
    cp -- "$package/$plugin/"{VagrusQuaestor.dll,README.md,CHANGELOG.md,LICENSE,THIRD-PARTY-NOTICES.md,SOURCE.txt} "$game/$plugin/"
    cp -R -- "$package/$plugin/src" "$game/$plugin/"
    cp -- "$package/$menu/"{mcm.json,mod.lua} "$game/$menu/"
fi
printf 'Quaestor: %s\n' "$game/$plugin/VagrusQuaestor.dll"
