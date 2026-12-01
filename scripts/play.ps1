# Starts the title with the settings this fork is played with (README.md, "How to run it").
#   scripts\play.ps1 -Exe <path of your own copy's executable>
# -Safe         without the newer, faster ways (the first thing to try when something is wrong)
# -RayTracing   the title's own ray-traced indirect light: lit interiors, about a third slower
# -Build        target\diag (the default, the build all measurements are of) or target\release
# -More         other settings: -More @{BRAVICE_PANEL='1'}
# Run it from a normal window, not as administrator: the driver then keeps its shader cache elsewhere.
param(
    [Parameter(Mandatory)][string]$Exe,
    [switch]$Safe,
    [switch]$RayTracing,
    [ValidateSet('diag', 'release')][string]$Build = 'diag',
    [hashtable]$More = @{}
)
$settings = @{
    BRAVICE_TEXTURE_NO_WAIT = '1'; BRAVICE_RELAY = '2'; BRAVICE_WIDE_BACK = '1'; BRAVICE_CARD_REHASH_RUNS = '1'
    BRAVICE_JOIN_COPIES = '1'; BRAVICE_INDIRECT_WINDOW = '1'; BRAVICE_RELAY_COPY = '1'; BRAVICE_CARD_STEPS = '2'
    BRAVICE_INDIRECT_BATCH = '2'; BRAVICE_MAP_THREADS = '1'; BRAVICE_TITLE_PRIORITIES = '0'; BRAVICE_CARD_AWAKE = '1'
    BRAVICE_SHOW_AFTER = '1'; BRAVICE_AMBIENT = '0.8'; BRAVICE_D3D12_DRED = 'light'; BRAVICE_SKIP_PIPELINES = 'none'
}
if ($Safe) {
    $settings.BRAVICE_UNDER_WIDE = '0'; $settings.BRAVICE_LAND_ECHO = '0'
} else {
    $settings.BRAVICE_THIN = '1'; $settings.BRAVICE_JOIN_PARTS = '8'; $settings.BRAVICE_UPLOAD_AHEAD = '1'
}
if ($RayTracing) { $settings.BRAVICE_BVH_BUILDER = '1' }
foreach ($k in $More.Keys) { $settings[$k] = $More[$k] }

$bravice = Join-Path $PSScriptRoot "..\target\$Build\bravice.exe"
if (-not (Test-Path $bravice)) { Write-Host "No $bravice. Build it first (README.md)."; return }
if (-not (Test-Path $Exe)) { Write-Host "No $Exe."; return }
# (Other settings left over in this window go; where your files are stays.)
$paths = 'BRAVICE_CONFIG', 'BRAVICE_GAME_DIR', 'BRAVICE_CACHE_DIR', 'BRAVICE_DATA_DIR'
Get-ChildItem Env:BRAVICE_* | Where-Object { $_.Name -notin $paths } | ForEach-Object { Remove-Item "Env:$($_.Name)" }
foreach ($k in $settings.Keys) { Set-Item "Env:$k" $settings[$k] }
$Exe = (Resolve-Path $Exe).Path
Push-Location (Join-Path $PSScriptRoot '..')   # bravice.toml is looked for here
try { & $bravice run $Exe --execute } finally { Pop-Location }
