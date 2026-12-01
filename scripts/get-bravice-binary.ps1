param(
    [Parameter(Mandatory = $true)]
    [string]$Destination
)

$ErrorActionPreference = 'Stop'
if ($env:OS -eq 'Windows_NT' -and $PSVersionTable.PSVersion.Major -lt 6) {
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
}

$repo = '0moonknight/BR_Matport-VI_Nvidia_AMD'
# Which release: runtime-tag.txt next to the scripts folder names it (the branch teste: test-build).
$tag = 'latest-build'
$tagFile = Join-Path (Split-Path $PSScriptRoot -Parent) 'runtime-tag.txt'
if (Test-Path -LiteralPath $tagFile) {
    $named = (Get-Content -LiteralPath $tagFile | Where-Object { $_.Trim() } | Select-Object -First 1)
    if ($named -and $named.Trim() -match '^[A-Za-z0-9._-]+$') { $tag = $named.Trim() }
}
$releaseUrl = "https://api.github.com/repos/$repo/releases/tags/$tag"
$headers = @{
    'Accept' = 'application/vnd.github+json'
    'User-Agent' = 'BR-Matport-VI-Nvidia-AMD'
}
$tempRoot = Join-Path $env:TEMP ("matport-runtime-" + [guid]::NewGuid().ToString('N'))

try {
    $release = Invoke-RestMethod -Uri $releaseUrl -Headers $headers -Method Get
    $exeAsset = $release.assets | Where-Object { $_.name -in 'bravice.exe','victory.exe' } | Select-Object -First 1
    $hashAsset = $release.assets | Where-Object { $_.name -in 'bravice.exe.sha256','victory.exe.sha256' } | Select-Object -First 1
    # A release of the launcher and the source only (v3.5.0 on): the runtime is the one the main
    # branch's build publishes under latest-build. The .tag file still names the release asked for,
    # so the play script does not take it for another version's.
    if ((-not $exeAsset -or -not $hashAsset) -and $tag -ne 'latest-build') {
        Write-Host "The release $tag carries no runtime: taking the one of latest-build."
        $release = Invoke-RestMethod -Uri "https://api.github.com/repos/$repo/releases/tags/latest-build" -Headers $headers -Method Get
        $exeAsset = $release.assets | Where-Object { $_.name -in 'bravice.exe','victory.exe' } | Select-Object -First 1
        $hashAsset = $release.assets | Where-Object { $_.name -in 'bravice.exe.sha256','victory.exe.sha256' } | Select-Object -First 1
    }
    if (-not $exeAsset -or -not $hashAsset) {
        throw 'The latest Windows build does not contain bravice.exe and its SHA-256 file yet.'
    }

    New-Item -ItemType Directory -Path $tempRoot -Force | Out-Null
    $downloadedExe = Join-Path $tempRoot 'bravice.exe'
    $downloadedHash = Join-Path $tempRoot 'bravice.exe.sha256'
    Invoke-WebRequest -Uri $exeAsset.browser_download_url -OutFile $downloadedExe -UseBasicParsing
    Invoke-WebRequest -Uri $hashAsset.browser_download_url -OutFile $downloadedHash -UseBasicParsing

    $hashText = Get-Content -LiteralPath $downloadedHash -Raw
    if ($hashText -notmatch '(?i)\b([0-9a-f]{64})\b') {
        throw 'The downloaded SHA-256 file is invalid.'
    }
    $expected = $Matches[1].ToUpperInvariant()
    $actual = (Get-FileHash -LiteralPath $downloadedExe -Algorithm SHA256).Hash.ToUpperInvariant()
    if ($actual -ne $expected) {
        throw "SHA-256 mismatch for the downloaded runtime (expected $expected, got $actual)."
    }

    $destinationDirectory = Split-Path -Parent $Destination
    New-Item -ItemType Directory -Path $destinationDirectory -Force | Out-Null
    Move-Item -LiteralPath $downloadedExe -Destination $Destination -Force
    Set-Content -LiteralPath "$Destination.tag" -Value $tag -Encoding ascii
    Write-Host "Prebuilt runtime downloaded and verified: $Destination"
}
finally {
    if (Test-Path -LiteralPath $tempRoot) {
        Remove-Item -LiteralPath $tempRoot -Recurse -Force -ErrorAction SilentlyContinue
    }
}
