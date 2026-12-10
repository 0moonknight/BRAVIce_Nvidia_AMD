# BRAVIce on the larp base: starts the game with larp.exe, taking the BRAVIce launcher's options.
#
# The launcher (BRA.VIce.exe) calls this script with the same parameters as BRAVIce's own
# play-foxhound.ps1, and keeps its choices in bravice-settings.txt (BRAVICE_MENU_* lines). Here they
# become larp's switches (LARP_*, docs/environment-variables.md) and the game is started with
#   larp.exe run <game_scarlett_master.exe> --console series-s|series-x --execute
#
#   .\scripts\play-foxhound.ps1                         the game in game-path.txt, Series S, DLSS quality
#   .\scripts\play-foxhound.ps1 -SeriesX -Dlss performance -FrameGen
#   .\scripts\play-foxhound.ps1 -Build diag             the diagnostics build (target\diag)
#   .\scripts\play-foxhound.ps1 -More @{LARP_TEXTURE_DETAIL='1'}   add or override larp switches
#
# In the game: F1 (or F10) settings, F3 the light reader (FPS, ms, GPU, VRAM), F9 larp's full panel.
# Logs go to %LOCALAPPDATA%\bravice-larp\logs; saves and the shader cache to %LOCALAPPDATA%\bravice-larp,
# apart from BRAVIce's own (%LOCALAPPDATA%\bravice).
param(
    [string]$Exe,
    [ValidateSet('diag', 'release')][string]$Build = 'release',
    [switch]$SeriesS,
    [switch]$SeriesX,
    [ValidateSet('1440', '1080to1440', '4k')][string]$Res = '1440',
    [ValidateSet('off', 'dlaa', 'quality', 'balanced', 'performance')][string]$Dlss = 'quality',
    [switch]$FrameGen,
    [switch]$NoFrameGen,
    [ValidateRange(2, 6)][int]$FrameGenX = 2,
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
$local = Join-Path $env:LOCALAPPDATA 'bravice-larp'
$logs = Join-Path $local 'logs'
New-Item -ItemType Directory -Force -Path $logs | Out-Null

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

# larp's switches.
$s = [ordered]@{}
$s.LARP_GAME_DIR = Split-Path $Exe -Parent
# The cache: the launcher's pipelines folder (BRAVICE_CACHE_DIR), else bravice-larp\cache. A folder that is
# BRAVIce's own cache (another format) gets larp's files in its "larp" subfolder: in the folder itself the two
# would empty each other's DirectStorage store and translate every shader again.
$cache = if ($env:BRAVICE_CACHE_DIR) { $env:BRAVICE_CACHE_DIR.Trim().Trim('"') } else { Join-Path $local 'cache' }
if ((Test-Path -LiteralPath (Join-Path $cache 'pipelines\known-pipelines.bin')) -or (Test-Path -LiteralPath (Join-Path $cache 'pipelines\host-pipelines.bin'))) {
    $cache = Join-Path $cache 'larp'
    Write-Host "BRAVIce's cache folder chosen: larp keeps its shaders and pipelines in $cache"
}
$s.LARP_CACHE_DIR = $cache
$s.LARP_DATA_DIR = Join-Path $local 'data'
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
    $s.LARP_FRAME_GENERATION = "$($FrameGenX)x"
    if ($FgType -ne 'auto') { $s.LARP_FRAME_GENERATOR = $FgType }
} else {
    $s.LARP_FRAME_GENERATION = 'off'
}
$s.LARP_FRAME_RATE = [string]$Fps
if (-not $SeriesS) {
    $s.LARP_RESOLUTION = switch ($Res) { '4k' { '4k' } default { '1440p' } }
}

# Textures, controls, the passes left out.
if ((Saved 'BRAVICE_LEVELS_ON_DEMAND') -eq '1') { $s.LARP_TEXTURE_DETAIL = '1' }
if ((Saved 'BRAVICE_MNK') -eq '1') {
    $s.LARP_CONTROLS = 'mnk'; $s.LARP_PROMPTS = 'keys'; $s.LARP_MOUSE_CAMERA = 'direct'; $s.LARP_KEYBOARD_DRIVING = '1'
} else {
    $s.LARP_CONTROLS = 'auto'
}
$leaveOut = Saved 'BRAVICE_LEAVE_OUT'
if ($leaveOut) { $s.LARP_LEAVE_OUT = $leaveOut }
if ($Cheats) { Write-Host 'The F11 mod menu is not in the larp base yet: started without it.' }
foreach ($k in $More.Keys) { $s[$k] = [string]$More[$k] }

# The runtime.
$larp = Join-Path $repo "target\$Build\larp.exe"
if (-not (Test-Path -LiteralPath $larp)) {
    Write-Host "Building $Build (first start; this takes some minutes) ..."
    Push-Location $repo
    try {
        if ($Build -eq 'diag') { cargo build --locked --profile diag -p larp --features diagnostics } else { cargo build --locked --release -p larp }
    } finally { Pop-Location }
    if (-not (Test-Path -LiteralPath $larp)) { Write-Host "Could not build $larp."; exit 3 }
}

# NVIDIA's shader heap. With the driver's default 512 MiB the card runs out after some
# minutes of play and Windows removes the device (0x887A0005, the crashes after 13-50 min).
# `larp nv-profile` reads it without Administrator; when it is unset or small, it is raised
# to 2048 MiB once, through one Administrator prompt (the profile matches larp.exe by name,
# so it holds for every folder). BRAVICE_NO_NV_PROFILE=1 skips it.
if ("$env:BRAVICE_NO_NV_PROFILE" -ne '1') {
    try {
        $heap = (& $larp nv-profile 2>&1 | ForEach-Object { "$_" }) -join "`n"
        $small = ($heap -match 'not set') -or [bool]([regex]::Matches($heap, 'shader heap (\d+) MiB') | Where-Object { [int]$_.Groups[1].Value -lt 1024 })
        if ($LASTEXITCODE -eq 0 -and $small) {
            Write-Host 'NVIDIA shader heap at the 512 MiB default: raising it to 2048 MiB (Windows asks for Administrator once).'
            $p = Start-Process -FilePath $larp -ArgumentList 'nv-profile', '--mb', '2048' -Verb RunAs -WindowStyle Hidden -Wait -PassThru
            if ($p.ExitCode -eq 0) { Write-Host 'NVIDIA shader heap: 2048 MiB.' } else { Write-Host "NVIDIA shader heap left as it was (code $($p.ExitCode))." }
        }
    } catch {
        Write-Host "NVIDIA shader heap left as it was: $($_.Exception.Message)"
    }
}

foreach ($k in $s.Keys) { Set-Item -Path "Env:$k" -Value $s[$k] }
$console = if ($SeriesS) { 'series-s' } else { 'series-x' }
$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$log = Join-Path $logs "bravice-larp-$stamp.log"
Write-Host "Log: $log"
Write-Host ("# console=$console build=$Build switches: " + (($s.GetEnumerator() | ForEach-Object { "$($_.Key)=$($_.Value)" }) -join ' '))

# Shaders made ahead: -Warm (the launcher's SHADERS button) only that, -Preload before the game.
if ($Warm -or $Preload) {
    Write-Host 'Preparing shaders and pipelines (larp preload) ...'
    $env:LARP_PRELOAD = '1'
    & $larp run $Exe --console $console --execute 2>&1 | ForEach-Object { "$_" } | Tee-Object -FilePath $log -Append
    Remove-Item Env:LARP_PRELOAD -ErrorAction SilentlyContinue
    if ($Warm) { exit $LASTEXITCODE }
}

$ErrorActionPreference = 'Continue'
& $larp run $Exe --console $console --execute 2>&1 | ForEach-Object { "$_" } | Tee-Object -FilePath $log -Append
$code = $LASTEXITCODE
if ($code -ne 0) {
    Write-Host "BRAVIce (larp) ended with code $code. Logs: $logs"
}
exit $code
