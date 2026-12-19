param([Parameter(Mandatory)][string] $GamePath)

$ErrorActionPreference = 'Stop'
if (Get-Process -Name Vagrus -ErrorAction SilentlyContinue) { throw 'Close Vagrus before installing Quaestor.' }
$game = (Resolve-Path -LiteralPath $GamePath).Path
$plugin = 'BepInEx/plugins/VagrusQuaestor'
$menu = 'Mods/VagrusQuaestor'

if (!(Test-Path -LiteralPath (Join-Path $game 'Vagrus.exe') -PathType Leaf) -or
    !(Test-Path -LiteralPath (Join-Path $game 'BepInEx/core/BepInEx.Unity.IL2CPP.dll') -PathType Leaf)) {
    throw 'Install BepInEx 6 for Unity IL2CPP in the Windows build of Vagrus first.'
}
if (!(Test-Path -LiteralPath (Join-Path $PSScriptRoot "$plugin/VagrusQuaestor.dll") -PathType Leaf) -or
    !(Test-Path -LiteralPath (Join-Path $PSScriptRoot "$menu/mcm.json") -PathType Leaf)) {
    throw 'Run this script from the extracted Quaestor release.'
}

if ($game -ne $PSScriptRoot) {
    $target = Join-Path $game $plugin
    $source = Join-Path $PSScriptRoot $plugin
    New-Item -ItemType Directory -Path $target -Force | Out-Null
    foreach ($file in 'VagrusQuaestor.dll','README.md','CHANGELOG.md','LICENSE','THIRD-PARTY-NOTICES.md','SOURCE.txt') {
        Copy-Item -LiteralPath (Join-Path $source $file) -Destination (Join-Path $target $file) -Force
    }
    Copy-Item -LiteralPath (Join-Path $source 'src') -Destination $target -Recurse -Force
    $menuTarget = Join-Path $game $menu
    New-Item -ItemType Directory -Path $menuTarget -Force | Out-Null
    foreach ($file in 'mcm.json','mod.lua') {
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot "$menu/$file") -Destination $menuTarget -Force
    }
}
Write-Output (Join-Path $game "$plugin/VagrusQuaestor.dll")
