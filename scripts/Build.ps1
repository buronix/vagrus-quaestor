param(
    [Parameter(Mandatory)][string] $GamePath,
    [string] $SourceRevision
)

$ErrorActionPreference = 'Stop'
$game = (Resolve-Path -LiteralPath $GamePath).Path
$source = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
if (!$SourceRevision) {
    if (Test-Path -LiteralPath (Join-Path $source '.git')) {
        $SourceRevision = git -C $source rev-parse HEAD
        if ($LASTEXITCODE -ne 0) { throw 'Unable to identify source commit.' }
    } elseif (Test-Path -LiteralPath (Join-Path $source '../SOURCE.txt')) {
        $sourceInfo = Get-Content -LiteralPath (Join-Path $source '../SOURCE.txt') -Raw
        if ($sourceInfo -match 'commit/([0-9a-f]{64}|[0-9a-f]{40})\b') { $SourceRevision = $Matches[1] }
    }
}
Push-Location $source
try {
    dotnet build src/Quaestor/Quaestor.csproj -c Release -t:PackageMod "-p:VagrusGameDir=$game" "-p:SourceRevisionId=$SourceRevision"
    if ($LASTEXITCODE -ne 0) { throw "dotnet build failed ($LASTEXITCODE)." }
} finally {
    Pop-Location
}
