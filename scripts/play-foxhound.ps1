# BRAVIce on the VODKA base (skuza-oss/vodka, a larp fork): starts the game with vodka.exe, taking the
# BRAVIce launcher's options.
#
# The launcher (BRA.VIce.exe) calls this script with the same parameters as BRAVIce's own
# play-foxhound.ps1, and keeps its choices in bravice-settings.txt (BRAVICE_MENU_* lines). Here they
# become the runtime's switches (LARP_*, the F10 options' variables) and the game is started with
#   vodka.exe run <game_scarlett_master.exe> --console series-s|series-x --execute
#
#   .\scripts\play-foxhound.ps1                         the game in game-path.txt, Series S, DLSS quality
#   .\scripts\play-foxhound.ps1 -SeriesX -Dlss performance -FrameGen
#   .\scripts\play-foxhound.ps1 -Build diag             the diagnostics build (target\diag)
#   .\scripts\play-foxhound.ps1 -More @{LARP_TEXTURE_DETAIL='1'}   add or override the runtime's switches
#
# In the game: F1 (or F10) settings, F9 the performance panel, F11 the trainer, F8 to the waypoint.
# Logs go to %LOCALAPPDATA%\bravice-vodka\logs; saves and the shader cache to %LOCALAPPDATA%\bravice-vodka.
# The first start copies the saves of the larp base (%LOCALAPPDATA%\bravice-larp\data), which stay as they are.
param(
    [string]$Exe,
    [ValidateSet('diag', 'release')][string]$Build = 'release',
    [switch]$SeriesS,
    [switch]$SeriesX,
    [ValidateSet('1440', '1080to1440', '4k')][string]$Res = '1440',
    [ValidateSet('off', 'dlaa', 'quality', 'balanced', 'performance')][string]$Dlss = 'quality',
    [switch]$FrameGen,
    [switch]$NoFrameGen,
    [ValidateRange(2, 6)][int]$FrameGenX = 2,  # VODKA makes at most 4x: more is 4x
    [switch]$FrameGenReady,
    [switch]$NoFrameGenReady,
    [ValidateSet('auto', 'dlss', 'fsr')][string]$FgType = 'auto',
    [ValidateRange(1, 1000)][int]$Fps = 1000,
    [switch]$Preload,
    [switch]$Warm,
    [switch]$Cheats,
    [switch]$NoAutoPreload,
    [switch]$NoLarpPorts,
    [hashtable]$More = @{}
)
$ErrorActionPreference = 'Stop'
if ($NoFrameGen) { $FrameGen = $false }
if ($SeriesX) { $SeriesS = $false }
$repo = Split-Path $PSScriptRoot -Parent
$local = Join-Path $env:LOCALAPPDATA 'bravice-vodka'
$logs = Join-Path $local 'logs'
New-Item -ItemType Directory -Force -Path $logs | Out-Null

# The saves of the larp base, copied once (never moved: that base keeps working with its own).
$data = Join-Path $local 'data'
$larpData = Join-Path $env:LOCALAPPDATA 'bravice-larp\data'
if (-not (Test-Path -LiteralPath $data) -and (Test-Path -LiteralPath $larpData)) {
    try {
        Copy-Item -LiteralPath $larpData -Destination $data -Recurse
        Write-Host "Saves of the larp base copied: $larpData -> $data"
    } catch {
        Write-Host "Could not copy the larp base's saves ($($_.Exception.Message)); starting with $data empty."
    }
}

# The game.
if (-not $Exe) {
    $pathFile = Join-Path $repo 'game-path.txt'
    if (Test-Path -LiteralPath $pathFile) { $Exe = (Get-Content -LiteralPath $pathFile -Raw).Trim().Trim('"') }
}
if (-not $Exe -or -not (Test-Path -LiteralPath $Exe)) {
    Write-Host "game_scarlett_master.exe not found ($Exe). Pick the game in the launcher, or write its path in game-path.txt."
    exit 2
}

# The launcher's saved options (BRAVICE_* lines of bravice-settings.txt).
$saved = @{}
$settingsFile = Join-Path $repo 'bravice-settings.txt'
if (Test-Path -LiteralPath $settingsFile) {
    foreach ($line in Get-Content -LiteralPath $settingsFile) {
        $t = $line.Trim()
        if ($t -match '^(BRAVICE_[A-Z0-9_]+)\s*=\s*(.*)$') { $saved[$Matches[1]] = $Matches[2].Trim() }
    }
}
function Saved([string]$key, [string]$default = '') { if ($saved.ContainsKey($key)) { $saved[$key] } else { $default } }
if (-not $PSBoundParameters.ContainsKey('Fps')) {
    $f = 0; if ([int]::TryParse((Saved 'BRAVICE_MENU_FPS' '1000'), [ref]$f) -and $f -ge 1 -and $f -le 1000) { $Fps = $f }
}
if (-not $PSBoundParameters.ContainsKey('Res')) {
    $r = Saved 'BRAVICE_MENU_RES' '1440'; if ($r -in '1440', '1080to1440', '4k') { $Res = $r }
}

# The runtime's switches.
$s = [ordered]@{}
$s.LARP_GAME_DIR = Split-Path $Exe -Parent
# The cache: the launcher's pipelines folder (BRAVICE_CACHE_DIR), in its "vodka" subfolder, else
# bravice-vodka\cache. That folder may hold the larp base's or BRAVIce's own cache (other formats): in the
# folder itself they would empty each other's DirectStorage store and translate every shader again.
$cache = if ($env:BRAVICE_CACHE_DIR) { Join-Path $env:BRAVICE_CACHE_DIR.Trim().Trim('"') 'vodka' } else { Join-Path $local 'cache' }
$s.LARP_CACHE_DIR = $cache
$s.LARP_DATA_DIR = $data
$dlssDir = Join-Path $repo 'bin\dlss'
if (Test-Path -LiteralPath (Join-Path $dlssDir 'nvngx_dlss.dll')) { $s.LARP_DLSS_PATH = $dlssDir }
$fsrDir = Join-Path $repo 'bin\fsr'
if (Test-Path -LiteralPath $fsrDir) { $s.LARP_FSR_PATH = $fsrDir }
$s.LARP_DISPLAY_MODE = 'borderless'
$s.LARP_PRELOAD_THREADS = 'high'

# Picture: the upscaler and its scale, frame generation, the cap, the output size.
# Frame generation needs an upscaler: asked for with DLSS off, DLSS runs at quality (2/3 of the output size):
# at native resolution (DLAA) an 8 GB card sat at 99% of its memory budget before its GPU was removed (logs of 2026-12-10).
if ($FrameGen -and $Dlss -eq 'off') {
    Write-Host 'Frame generation asked for with DLSS off: DLSS at quality so it can generate.'
    $Dlss = 'quality'
}
switch ($Dlss) {
    'off' { $s.LARP_UPSCALER = 'off' }
    'dlaa' { $s.LARP_UPSCALER = 'dlss'; $s.LARP_UPSCALER_SCALE = 'native' }
    default { $s.LARP_UPSCALER = 'dlss'; $s.LARP_UPSCALER_SCALE = $Dlss }
}
if ($FrameGen -and $Dlss -ne 'off') {
    $s.LARP_FRAME_GENERATION = "$([Math]::Min($FrameGenX, 4))x"
    if ($FgType -ne 'auto') { $s.LARP_FRAME_GENERATOR = $FgType }
} else {
    $s.LARP_FRAME_GENERATION = 'off'
}
$s.LARP_FRAME_RATE = [string]$Fps
if (-not $SeriesS) {
    $s.LARP_RESOLUTION = switch ($Res) { '4k' { '3840x2160' } default { '2560x1440' } }
}

# Textures, controls, the passes left out.
if ((Saved 'BRAVICE_LEVELS_ON_DEMAND') -eq '1') { $s.LARP_TEXTURE_DETAIL = '1' }
if ((Saved 'BRAVICE_MNK') -eq '1') {
    # Keyboard driving is on in VODKA's bindings.ini by default (KeyboardDriving = 1).
    $s.LARP_CONTROLS = 'mnk'; $s.LARP_PROMPTS = 'keys'
} else {
    $s.LARP_CONTROLS = 'auto'
}
# The launcher's "no heat haze" (BRAVICE_LEAVE_OUT with the heat haze shader) is VODKA's F10 heat_haze option.
$leaveOut = Saved 'BRAVICE_LEAVE_OUT'
if ($leaveOut) { $s.LARP_HEAT_HAZE = 'off' }
# The F11 trainer is always in the runtime; -Cheats is kept for the launcher's calls.
foreach ($k in $More.Keys) { $s[$k] = [string]$More[$k] }

# The runtime.
$larp = Join-Path $repo "target\$Build\vodka.exe"
if (-not (Test-Path -LiteralPath $larp)) {
    Write-Host "Building $Build (first start; this takes some minutes) ..."
    Push-Location $repo
    try {
        if ($Build -eq 'diag') { cargo build --locked --profile diag -p larp --features diagnostics } else { cargo build --locked --release -p larp }
    } finally { Pop-Location }
    if (-not (Test-Path -LiteralPath $larp)) { Write-Host "Could not build $larp."; exit 3 }
}


# VODKA loads Microsoft's Agility SDK runtime from D3D12\ beside vodka.exe and makes no device without it
# (larp did not need it). The first start fetches it with VODKA's own downloader (pinned SHA-256).
$agility = Join-Path (Split-Path $larp -Parent) 'D3D12\D3D12Core.dll'
if (-not (Test-Path -LiteralPath $agility)) {
    Write-Host 'Direct3D 12 Agility SDK missing beside vodka.exe: fetching it (scripts\get-runtimes.ps1 -Components D3D12) ...'
    & (Join-Path $PSScriptRoot 'get-runtimes.ps1') -Destination (Split-Path $larp -Parent) -Components D3D12
    if (-not (Test-Path -LiteralPath $agility)) { Write-Host "Could not install $agility."; exit 4 }
}
# NVIDIA's shader heap. With the driver's default the card runs out after some minutes of play and
# Windows removes the device (0x887A0005, the crashes after 13-50 min). `vodka nv-profile` sets the larger
# heap in vodka.exe's driver profile; exit code 2 means it needs Administrator, asked for once (one
# Windows prompt); 0 set or already there, 3 nothing to do (no NVIDIA). BRAVICE_NO_NV_PROFILE=1 skips it.
if ("$env:BRAVICE_NO_NV_PROFILE" -ne '1') {
    try {
        & $larp nv-profile 2>&1 | ForEach-Object { "$_" } | Out-Null
        if ($LASTEXITCODE -eq 2) {
            Write-Host 'NVIDIA shader heap: setting it in the driver profile (Windows asks for Administrator once).'
            $p = Start-Process -FilePath $larp -ArgumentList 'nv-profile' -Verb RunAs -WindowStyle Hidden -Wait -PassThru
            if ($p.ExitCode -eq 0) { Write-Host 'NVIDIA shader heap: set.' } else { Write-Host "NVIDIA shader heap left as it was (code $($p.ExitCode))." }
        }
    } catch {
        Write-Host "NVIDIA shader heap left as it was: $($_.Exception.Message)"
    }
}

foreach ($k in $s.Keys) { Set-Item -Path "Env:$k" -Value $s[$k] }
$console = if ($SeriesS) { 'series-s' } else { 'series-x' }
$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$log = Join-Path $logs "bravice-vodka-$stamp.log"
Write-Host "Log: $log"
Write-Host ("# console=$console build=$Build switches: " + (($s.GetEnumerator() | ForEach-Object { "$($_.Key)=$($_.Value)" }) -join ' '))

# Shaders made ahead: -Warm (the launcher's SHADERS button) only that, -Preload before the game.
if ($Warm -or $Preload) {
    Write-Host 'Preparing shaders and pipelines (preload) ...'
    $env:LARP_PRELOAD = '1'
    & $larp run $Exe --console $console --execute 2>&1 | ForEach-Object { "$_" } | Tee-Object -FilePath $log -Append
    Remove-Item Env:LARP_PRELOAD -ErrorAction SilentlyContinue
    if ($Warm) { exit $LASTEXITCODE }
}

$ErrorActionPreference = 'Continue'
& $larp run $Exe --console $console --execute 2>&1 | ForEach-Object { "$_" } | Tee-Object -FilePath $log -Append
$code = $LASTEXITCODE
if ($code -ne 0) {
    Write-Host "BRAVIce (VODKA) ended with code $code. Logs: $logs"
}
exit $code
