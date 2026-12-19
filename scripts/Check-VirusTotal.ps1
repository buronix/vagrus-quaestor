#Requires -Version 7.2

param(
    [Parameter(Mandatory)][string] $PackagePath,
    [switch] $HashesOnly,
    [switch] $SubmitMissing,
    [string] $EvidenceDirectory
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

    if ($requestClock.IsRunning -and $requestClock.ElapsedMilliseconds -lt 16000) {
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
    # Some file reports contain empty JSON property names and arrive as raw text.
    if ($body -is [string] -and $body.TrimStart().StartsWith('{')) {
        $body = ConvertFrom-Json -InputObject $body -AsHashtable
    }
    if ($statusCode -eq 429) { throw 'VirusTotal rate limit reached. Retry after the quota resets.' }
    [pscustomobject] @{ StatusCode = $statusCode; Body = $body }
}

function Get-ReportProperties {
    param($Report)
    if ($Report -is [Collections.IDictionary]) {
        foreach ($name in $Report.Keys) {
            [pscustomobject]@{ Name = $name; Value = $Report[$name] }
        }
        return
    }
    $Report.PSObject.Properties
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
            if ($analysis.Body.data.attributes.status -eq 'completed') {
                if ($analysis.Body.meta.file_info.sha256 -ne $Artifact.Hash) {
                    throw 'Completed analysis hash does not match the submitted file.'
                }
                return $analysis.Body
            }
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
        SigmaCounts = $null
        SigmaRules = @()
        CrowdsourcedYara = @()
        CrowdsourcedIds = @()
        SandboxVerdicts = $null
        Tags = @()
        BehaviourReports = @()
        Relationships = @()
        Community = $null
        UnavailableSections = @()
    }

    if (!$HashesOnly) {
        $report = Invoke-VirusTotalRequest -Endpoint "files/$hash"
        $completedAnalysis = $null
        if ($SubmitMissing -and ($report.StatusCode -eq 404 -or
            ($report.StatusCode -eq 200 -and $report.Body.data.id -eq $hash -and !$report.Body.data.attributes.last_analysis_date))) {
            $completedAnalysis = Submit-VirusTotalArtifact -Artifact $artifact
            $report = Invoke-VirusTotalRequest -Endpoint "files/$hash"
        }
        if ($EvidenceDirectory) {
            New-Item -ItemType Directory -Force -Path $EvidenceDirectory | Out-Null
            $report.Body | ConvertTo-Json -Depth 50 | Set-Content -LiteralPath (Join-Path $EvidenceDirectory "$hash-file.json") -Encoding utf8
            if ($completedAnalysis) {
                $completedAnalysis | ConvertTo-Json -Depth 50 | Set-Content -LiteralPath (Join-Path $EvidenceDirectory "$hash-analysis.json") -Encoding utf8
            }
        }
        switch ($report.StatusCode) {
            404 { $result.Status = 'NoReport' }
            200 {
                $attributes = $report.Body.data.attributes
                if ($attributes.sha256 -and $attributes.sha256 -ne $hash) { throw 'VirusTotal returned a report for a different file.' }
                $counts = $attributes.last_analysis_stats
                if (!$attributes.sha256) { $result.UnavailableSections += 'File details' }
                $result.SigmaCounts = $attributes.sigma_analysis_stats
                $result.SigmaRules = @($attributes.sigma_analysis_results | Where-Object { $_ })
                $result.CrowdsourcedYara = @($attributes.crowdsourced_yara_results | Where-Object { $_ })
                $result.CrowdsourcedIds = @($attributes.crowdsourced_ids_results | Where-Object { $_ })
                $result.SandboxVerdicts = $attributes.sandbox_verdicts
                $result.Tags = @($attributes.tags | Where-Object { $_ })
                $result.Status = 'NoAnalysis'
                if ($attributes.last_analysis_date -and $counts) {
                    $result.AnalysedAtUtc = [DateTimeOffset]::FromUnixTimeSeconds($attributes.last_analysis_date).UtcDateTime
                    $result.EngineCounts = $counts
                    if ($counts.malicious -gt 0 -or $counts.suspicious -gt 0) {
                        $result.Status = 'Detections'
                        $result.Detections = @((Get-ReportProperties $attributes.last_analysis_results) |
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
        if ($result.Status -eq 'NoAnalysis' -and $completedAnalysis) {
            $result.EngineCounts = $completedAnalysis.data.attributes.stats
            $result.AnalysedAtUtc = [DateTimeOffset]::FromUnixTimeSeconds($completedAnalysis.data.attributes.date).UtcDateTime
            $result.Status = 'ReviewRequired'
        }
        # Inspect the behavioural report independently of the antivirus engine results.
        foreach ($section in 'behaviours','bundled_files','dropped_files','comments') {
            $endpoint = "files/$hash/${section}?limit=40"
            $records = [Collections.Generic.List[object]]::new()
            $page = 0
            do {
                $response = Invoke-VirusTotalRequest -Endpoint $endpoint
                $page++
                if ($EvidenceDirectory) {
                    $response.Body | ConvertTo-Json -Depth 50 | Set-Content -LiteralPath (Join-Path $EvidenceDirectory "$hash-$section-$page.json") -Encoding utf8
                }
                if ($response.StatusCode -ne 200 -or !((($response.Body -is [Collections.IDictionary]) -and $response.Body.Contains('data')) -or $response.Body.PSObject.Properties['data'])) {
                    $result.UnavailableSections += "$section (page $page)"
                    break
                }
                foreach ($record in $response.Body.data) { $records.Add($record) }
                $endpoint = $null
                if ($response.Body.links.next) {
                    $next = [uri]$response.Body.links.next
                    if ($next.Scheme -ne 'https' -or $next.Host -ne 'www.virustotal.com' -or $next.UserInfo -or
                        !$next.AbsolutePath.StartsWith("/api/v3/files/$hash/$section")) {
                        throw 'Unexpected VirusTotal pagination link.'
                    }
                    $endpoint = $next.PathAndQuery.Substring('/api/v3/'.Length)
                }
            } while ($endpoint)
            if (!$records.Count) {
                if ($section -eq 'behaviours') { $result.UnavailableSections += 'Behaviour analysis pending or unavailable' }
                continue
            }
            switch ($section) {
                'behaviours' {
                    $result.BehaviourReports = @($records | ForEach-Object {
                        [pscustomobject]@{
                            Sandbox = $_.attributes.sandbox_name
                            Sigma = $_.attributes.sigma_analysis_results
                            Verdicts = $_.attributes.verdicts
                            Signatures = $_.attributes.signature_matches
                            Mitre = $_.attributes.mitre_attack_techniques
                            Mbc = $_.attributes.mbc
                            Processes = $_.attributes.processes_created
                            Commands = $_.attributes.command_executions
                            FilesDropped = $_.attributes.files_dropped
                            Network = $_.attributes.ip_traffic
                            Dns = $_.attributes.dns_lookups
                            Http = $_.attributes.http_conversations
                        }
                    })
                    if (!$result.BehaviourReports.Count) { $result.UnavailableSections += 'Behaviour analysis pending or unavailable' }
                }
                'comments' { $result.Community = @($records | ForEach-Object { $_.attributes.text }) }
                default {
                    $result.Relationships += [pscustomobject]@{ Type=$section; Files=@($records | Select-Object id,type,@{Name='Name';Expression={$_.attributes.meaningful_name}},@{Name='Counts';Expression={$_.attributes.last_analysis_stats}}) }
                }
            }
        }
        $behaviourSigma = @($result.BehaviourReports | ForEach-Object { $_.Sigma } | Where-Object { $_ })
        $sandboxAlerts = @((Get-ReportProperties $result.SandboxVerdicts) | Where-Object { $_.Value.category -in 'malicious','suspicious' })
        if ($result.SigmaRules.Count -or $behaviourSigma.Count -or $result.CrowdsourcedYara.Count -or
            $result.CrowdsourcedIds.Count -or $sandboxAlerts.Count -or $result.UnavailableSections.Count) {
            if ($result.Status -ne 'Detections') { $result.Status = 'ReviewRequired' }
        }
        if ($result.EngineCounts.failure -gt 0 -or $result.EngineCounts.timeout -gt 0 -or
            $result.EngineCounts.'confirmed-timeout' -gt 0) {
            if ($result.Status -ne 'Detections') { $result.Status = 'ReviewRequired' }
        }
        $reviewRequired = $reviewRequired -or $result.Status -ne 'NoDetectionsReported'
    }

    [pscustomobject] $result
}

if ($reviewRequired) {
    throw 'At least one artifact requires review. Check the report status above.'
}
