#Requires -Version 7.2

param(
    [Parameter(Mandatory)][string] $PackagePath,
    [switch] $HashesOnly,
    [switch] $SubmitMissing
)

$ErrorActionPreference = 'Stop'
if ($HashesOnly -and $SubmitMissing) {
    throw 'Use either -HashesOnly or -SubmitMissing.'
}

$apiKey = $env:VIRUSTOTAL_API_KEY
if (!$HashesOnly -and !$apiKey -and $IsWindows) {
    $readCredential = @'
$ErrorActionPreference = 'Stop'
try {
    $null = [Windows.Security.Credentials.PasswordVault,Windows.Security.Credentials,ContentType=WindowsRuntime]
    $vault = New-Object Windows.Security.Credentials.PasswordVault
    $credential = $vault.Retrieve('Vagrus Quaestor / VirusTotal', 'api-key')
    $credential.RetrievePassword()
    $credential.Password
} catch {
    exit 1
}
'@
    $apiKey = powershell.exe -NoProfile -NonInteractive -Command $readCredential
}
if (!$HashesOnly -and [string]::IsNullOrWhiteSpace($apiKey)) {
    throw 'Set VIRUSTOTAL_API_KEY for the current process or use -HashesOnly.'
}

$requestClock = [Diagnostics.Stopwatch]::new()
function Invoke-VirusTotalRequest {
    param([string] $Endpoint, [IO.FileInfo] $File)

    if ($SubmitMissing -and $requestClock.IsRunning -and $requestClock.ElapsedMilliseconds -lt 16000) {
        Start-Sleep -Milliseconds (16000 - $requestClock.ElapsedMilliseconds)
    }
    $requestClock.Restart()
    $request = @{
        Uri = "https://www.virustotal.com/api/v3/$Endpoint"
        Headers = @{ 'x-apikey' = $apiKey }
        TimeoutSec = 30
        MaximumRedirection = 0
        SkipHttpErrorCheck = $true
        StatusCodeVariable = 'statusCode'
    }
    if ($File) {
        $request.Method = 'Post'
        $request.Form = @{ file = $File }
    }
    $body = Invoke-RestMethod @request
    if ($statusCode -eq 429) { throw 'VirusTotal rate limit reached. Retry after the quota resets.' }
    [pscustomobject] @{ StatusCode = $statusCode; Body = $body }
}

function Submit-VirusTotalArtifact {
    param([hashtable] $Artifact)

    $temporaryDirectory = $null
    try {
        $file = $package
        if ($Artifact.ExtractFromZip) {
            $temporaryDirectory = Join-Path ([IO.Path]::GetTempPath()) "quaestor-vt-$([guid]::NewGuid())"
            $null = New-Item -ItemType Directory -Path $temporaryDirectory
            $temporaryFile = Join-Path $temporaryDirectory $Artifact.File
            $archive = [IO.Compression.ZipFile]::OpenRead($package.FullName)
            try {
                [IO.Compression.ZipFileExtensions]::ExtractToFile($archive.GetEntry($entryName), $temporaryFile)
            }
            finally { $archive.Dispose() }
            $file = Get-Item -LiteralPath $temporaryFile
        }
        if ($file.Length -gt 32MB) { throw "VirusTotal direct uploads are limited to 32 MB: $($file.Name)." }
        if ((Get-FileHash -LiteralPath $file.FullName).Hash -ne $Artifact.Hash) {
            throw "File changed before VirusTotal submission: $($Artifact.File)."
        }
        $submission = Invoke-VirusTotalRequest -Endpoint 'files' -File $file
        $analysisId = $submission.Body.data.id
        if ($submission.StatusCode -ne 200 -or !$analysisId) {
            throw "VirusTotal submission failed with HTTP $($submission.StatusCode) for $($Artifact.File)."
        }
        Write-Host "Submitted $($Artifact.File) to VirusTotal: $analysisId"
        $deadline = [DateTime]::UtcNow.AddMinutes(5)
        do {
            $analysis = Invoke-VirusTotalRequest -Endpoint "analyses/$([uri]::EscapeDataString($analysisId))"
            if ($analysis.StatusCode -ne 200) { throw "VirusTotal analysis returned HTTP $($analysis.StatusCode)." }
            if ($analysis.Body.data.attributes.status -eq 'completed') { return }
        } while ([DateTime]::UtcNow -lt $deadline)
        throw "VirusTotal analysis still pending for $($Artifact.File). Run the check again later."
    }
    finally {
        if ($temporaryDirectory) {
            if (Test-Path -LiteralPath $temporaryFile) { Remove-Item -LiteralPath $temporaryFile -Force }
            Remove-Item -LiteralPath $temporaryDirectory
        }
    }
}

$package = Get-Item -LiteralPath $PackagePath
$archive = [IO.Compression.ZipFile]::OpenRead($package.FullName)
try {
    $pluginPath = 'BepInEx/plugins/VagrusQuaestor/VagrusQuaestor.dll'
    $entries = @($archive.Entries | Where-Object { $_.FullName.Replace('\', '/') -ceq $pluginPath })
    if ($entries.Count -ne 1) {
        throw "Expected exactly one $pluginPath in $($package.Name)."
    }

    $entryName = $entries[0].FullName
    $stream = $entries[0].Open()
    try { $pluginHash = (Get-FileHash -InputStream $stream).Hash.ToLowerInvariant() }
    finally { $stream.Dispose() }
}
finally { $archive.Dispose() }

$artifacts = @(
    @{ File = $package.Name; Hash = (Get-FileHash -LiteralPath $package.FullName).Hash.ToLowerInvariant() }
    @{ File = 'VagrusQuaestor.dll'; Hash = $pluginHash; ExtractFromZip = $true }
)

$reviewRequired = $false
foreach ($artifact in $artifacts) {
    $hash = $artifact.Hash
    $result = [ordered]@{
        File = $artifact.File
        SHA256 = $hash
        ReportUrl = "https://www.virustotal.com/gui/file/$hash"
        Status = 'HashesOnly'
        AnalysedAtUtc = $null
        EngineCounts = $null
        Detections = @()
    }

    if (!$HashesOnly) {
        $report = Invoke-VirusTotalRequest -Endpoint "files/$hash"
        if ($report.StatusCode -eq 404 -and $SubmitMissing) {
            Submit-VirusTotalArtifact -Artifact $artifact
            $report = Invoke-VirusTotalRequest -Endpoint "files/$hash"
        }
        switch ($report.StatusCode) {
            404 { $result.Status = 'NoReport' }
            200 {
                $attributes = $report.Body.data.attributes
                if ($attributes.sha256 -ne $hash) { throw 'VirusTotal returned a report for a different file.' }
                $counts = $attributes.last_analysis_stats
                $result.Status = 'NoAnalysis'
                if ($attributes.last_analysis_date -and $counts) {
                    $result.AnalysedAtUtc = [DateTimeOffset]::FromUnixTimeSeconds($attributes.last_analysis_date).UtcDateTime
                    $result.EngineCounts = $counts
                    if ($counts.malicious -gt 0 -or $counts.suspicious -gt 0) {
                        $result.Status = 'Detections'
                        $result.Detections = @($attributes.last_analysis_results.PSObject.Properties |
                            Where-Object { $_.Value.category -in 'malicious', 'suspicious' } |
                            ForEach-Object { "$($_.Name): $($_.Value.result)" })
                    }
                    elseif ($counts.harmless -gt 0 -or $counts.undetected -gt 0) {
                        $result.Status = 'NoDetectionsReported'
                    }
                }
            }
            default { throw "VirusTotal returned HTTP $($report.StatusCode) for $($artifact.File)." }
        }
        $reviewRequired = $reviewRequired -or $result.Status -ne 'NoDetectionsReported'
    }

    [pscustomobject] $result
}

if ($reviewRequired) {
    throw 'At least one artifact requires review. Check the report status above.'
}
