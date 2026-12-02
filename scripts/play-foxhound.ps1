# Starts your own copy of the title on foxhound with the settings tested on an RTX 4070 SUPER (Series X profile,
# 2560x1440 output, DLSS Quality when NVIDIA Streamline is set up).
#
#   .\scripts\play-foxhound.ps1 -Exe 'D:\MyDump\game_scarlett_master.exe'
#   .\scripts\play-foxhound.ps1 -Exe ... -Dlss off            the title's own upscaling, no DLSS
#   .\scripts\play-foxhound.ps1 -Exe ... -Dlss balanced -FrameGen
#   .\scripts\play-foxhound.ps1 -Exe ... -SeriesS             Series S profile (1280x720 inside, faster, softer)
#   .\scripts\play-foxhound.ps1 -Exe ... -Build diag          diagnostics build (slower; captures, timelines)
#   .\scripts\play-foxhound.ps1 -Exe ... -More @{BRAVICE_AMBIENT_SPECULAR='0'}   add or override switches
#
# In the game, F1 opens a settings menu (arrow keys pick and change, Enter does it). What it saves goes to
# bravice-settings.txt in the repository's folder is applied at every start; an explicit -FgType
# takes precedence over the saved F1 choice. Delete that file to return to the script defaults.
#
# The first start downloads the prebuilt layer (or builds from source if needed), then prepares NVIDIA's DLSS files if DLSS is enabled. Run from a normal window, not as administrator. Each run writes a log to
# %LOCALAPPDATA%\bravice\logs. Every BRAVICE_... switch is described in a comment where the code reads it.
param(
    # The game's executable; left out: the path in game-path.txt beside the scripts folder.
    [string]$Exe,
    [ValidateSet('diag', 'release')][string]$Build = 'release',
    [switch]$SeriesS,
    # Explicit Series X selection lets the launcher override a saved F1 Series S choice.
    [switch]$SeriesX,
    # 1440: output and scene 2560x1440 (Series X, the image is patched); 1080to1440: scene 1920x1080 upscaled by
    # the title; 4k: the stock Series X output (3840x2160).
    [ValidateSet('1440', '1080to1440', '4k')][string]$Res = '1440',
    # Native internal scene resolution (WIDTHxHEIGHT), independent of output. Requires the title's temporal path: DLSS/FSR upscaling must be off.
    [ValidatePattern('^\\d{3,4}x\\d{3,4}
    [ValidateSet('off', 'dlaa', 'quality', 'balanced', 'performance')][string]$Dlss = 'quality',
    # DLSS Frame Generation (RTX 40 or later, hardware-accelerated GPU scheduling on); needs DLSS.
    [switch]$FrameGen,
    # Explicitly keep frame generation off, overriding a saved F1 setting.
    [switch]$NoFrameGen,
    # Frames shown for each one rendered with -FrameGen: 2 to 6 (more than 2 needs an RTX 50; the layer asks the
    # driver how many this card does and gives no more).
    [ValidateRange(2, 6)][int]$FrameGenX = 2,
    # Frame generation is made ready at every start with Streamline, on or off, so that the F1 menu switches it
    # and changes its amount while playing. Only with -FrameGenReady now: ready but off, Streamline's swap chain
    # held this PC's frames at 14 a second (20 without), so frame generation off is off unless asked.
    [switch]$FrameGenReady,
    # (The default now; still taken.)
    [switch]$NoFrameGenReady,
    # Which frame generation: auto (DLSS Frame Generation where it runs, else AMD's FSR 3), dlss, or fsr (FSR 3
    # even on an RTX 40/50; 2X only). FSR 3 needs AMD's FidelityFX DLLs (BRAVICE_FIDELITYFX_DIR, else
    # amd-sdk\FidelityFX\bin here, where Get-AMD-FSR.cmd puts them) and DLSS upscaling on both console profiles.
    [ValidateSet('auto', 'dlss', 'fsr')][string]$FgType = 'auto',
    # Frames begin every 1/Fps s whatever the title asks (it asks 1/30). 1000, the default: no cap, a frame
    # begins as soon as the last is done. 30: the title's own rate.
    [ValidateRange(1, 1000)][int]$Fps = 1000,
    # Every shader and the loading pipelines made first (`bravice preload`), then the game; the F1 menu's
    # PRELOAD SHADERS starts this again with it.
    [switch]$Preload,
    # Matport launcher's SHADERS button: the pipelines earlier runs drew with are made ahead, with this
    # start's switches set (the translations depend on them), then nothing else is started.
    [switch]$Warm,
    # Matport: the F11 mod menu's cheats (BRAVICE_CHEATS=1; off unless asked, the launcher's switch).
    [switch]$Cheats,
    # Matport: no automatic shader preparation before the first start of a build (see below).
    [switch]$NoAutoPreload,
    [hashtable]$More = @{}
)
$fgTypeWasSpecified = $PSBoundParameters.ContainsKey('FgType')
# Explicit launcher choices take precedence over saved F1 settings.
$dlssWasSpecified = $PSBoundParameters.ContainsKey('Dlss')
$seriesProfileWasSpecified = $PSBoundParameters.ContainsKey('SeriesS') -or $PSBoundParameters.ContainsKey('SeriesX')
$frameGenWasSpecified = $PSBoundParameters.ContainsKey('FrameGen') -or $PSBoundParameters.ContainsKey('NoFrameGen')
$frameGenXWasSpecified = $PSBoundParameters.ContainsKey('FrameGenX')
if ($NoFrameGen) { $FrameGen = $false }
if ($SeriesX) { $SeriesS = $false }
$repo = Split-Path $PSScriptRoot -Parent
# The runtime was VIctory before it was BRAVIce (2026-12-01). What an earlier version left keeps working:
# VICTORY_... switches set by hand count as BRAVICE_... (unless that one is set), the folder
# %LOCALAPPDATA%\victory (translated shaders, pipeline library, SSD cache, saves, logs) moves to
# %LOCALAPPDATA%\bravice before anything is written there, and victory-settings.txt (the F1 menu's
# choices) becomes bravice-settings.txt. bravice.exe does the same for what starts it another way.
foreach ($old in @(Get-ChildItem Env: | Where-Object { $_.Name -like 'VICTORY_?*' })) {
    $new = 'BRAVICE_' + $old.Name.Substring(8)
    if (-not (Test-Path "Env:$new")) { Set-Item "Env:$new" $old.Value }
}
# Renames only ([IO.Directory]::Move, [IO.File]::Move: instant on one drive), never a copy: Move-Item copied a
# folder file by file when its rename failed, and 270,000 translated shaders kept PLAY at "Preparando" for many
# minutes (2026-12-01). Into a folder that is there already, each entry it lacks; what cannot be renamed stays.
function Move-OldInto([string]$Old, [string]$New) {
    if (-not [IO.Directory]::Exists($Old)) { return }
    if (-not [IO.Directory]::Exists($New) -and -not [IO.File]::Exists($New)) {
        try { [IO.Directory]::Move($Old, $New); return } catch { }
        try { [void][IO.Directory]::CreateDirectory($New) } catch { return }
    }
    foreach ($file in [IO.Directory]::GetFiles($Old)) {
        $to = [IO.Path]::Combine($New, [IO.Path]::GetFileName($file))
        if (-not [IO.File]::Exists($to) -and -not [IO.Directory]::Exists($to)) { try { [IO.File]::Move($file, $to) } catch { } }
    }
    foreach ($dir in [IO.Directory]::GetDirectories($Old)) {
        Move-OldInto $dir ([IO.Path]::Combine($New, [IO.Path]::GetFileName($dir)))
    }
    try { [IO.Directory]::Delete($Old) } catch { }
}
$oldData = Join-Path $env:LOCALAPPDATA 'victory'
if ([IO.Directory]::Exists($oldData)) {
    Write-Host 'Moving the files of the earlier version (VIctory) to the BRAVIce folder...'
    Move-OldInto $oldData (Join-Path $env:LOCALAPPDATA 'bravice')
}
$oldMenu = Join-Path $repo 'victory-settings.txt'
if ((Test-Path -LiteralPath $oldMenu) -and -not (Test-Path -LiteralPath (Join-Path $repo 'bravice-settings.txt'))) {
    $text = [IO.File]::ReadAllText($oldMenu) -replace '(?m)^(\s*)VICTORY_', '$1BRAVICE_'
    [IO.File]::WriteAllText((Join-Path $repo 'bravice-settings.txt'), $text, (New-Object Text.UTF8Encoding $false))
    try { Remove-Item -LiteralPath $oldMenu -ErrorAction Stop } catch { }
}
# Portable: nothing of one PC is written in the files. The game's path comes from -Exe or game-path.txt
# (one line, made by the launcher), the game folder from it, the cache under %LOCALAPPDATA%.
$gamePathFile = Join-Path $repo 'game-path.txt'
if (-not $Exe -and (Test-Path -LiteralPath $gamePathFile)) {
    $Exe = (Get-Content -LiteralPath $gamePathFile | Where-Object { $_.Trim() } | Select-Object -First 1).Trim().Trim('"')
}
if (-not $Exe) { Write-Host "Where is the game? Give -Exe '...\game_scarlett_master.exe', or put that path in $gamePathFile."; return }
if (-not $env:BRAVICE_GAME_DIR) { $env:BRAVICE_GAME_DIR = [IO.Path]::GetDirectoryName($Exe) }
if (-not $env:BRAVICE_CACHE_DIR) { $env:BRAVICE_CACHE_DIR = Join-Path $env:LOCALAPPDATA 'bravice\cache-nv9' }# The F1 menu's "PRELOAD SHADERS" restarts this with -Preload (and BRAVICE_PRELOAD=1, read here before the
# switches below are cleared).
$preload = $Preload -or $env:BRAVICE_PRELOAD -eq '1'
# (Read before the switches are cleared below.)
$prepBesideGame = $env:BRAVICE_PREP_BESIDE_GAME -eq '1'
# What the F1 menu saved: its own choices (BRAVICE_MENU_...) stand in for this script's options, and its
# switches go over the settings below. An empty value unsets a switch.
$menuFile = Join-Path $repo 'bravice-settings.txt'
$menu = [ordered]@{}
if (Test-Path -LiteralPath $menuFile) {
    foreach ($line in Get-Content -LiteralPath $menuFile) {
        if ($line -match '^\s*(BRAVICE_[A-Z0-9_]+)\s*=(.*)$') { $menu[$Matches[1]] = $Matches[2].Trim() }
    }
}
$fpsWanted = $Fps
if (-not $seriesProfileWasSpecified -and $menu.Contains('BRAVICE_MENU_CONSOLE')) { $SeriesS = $menu['BRAVICE_MENU_CONSOLE'] -eq 'series-s' }
$savedResolution = $menu['BRAVICE_MENU_RES']
$legacyResolution = $savedResolution -in '1440', '1080to1440', '4k'
$legacySeriesSResolution = $savedResolution -eq 'series-s-1080'
if ($legacyResolution -and -not $SeriesS) { $Res = $savedResolution }
$outputResolution = if ($legacySeriesSResolution) {
    '1920x1080'
} elseif ($legacyResolution -and $SeriesS) {
    # Older Series S launcher files stored the inactive Series X choice here.
    '1920x1080'
} elseif ($SeriesS -and -not $PSBoundParameters.ContainsKey('Res') -and [string]::IsNullOrWhiteSpace($savedResolution)) {
    # Preserve the script's original Series S default when no output was selected.
    '1920x1080'
} else {
    switch ($Res) {
        '1440' { '2560x1440' }
        '1080to1440' { '2560x1440' }
        '4k' { '3840x2160' }
    }
}
if ($savedResolution -match '^(640x480|720x480|720x576|1280x720|1600x900|1920x1080|2560x1440|3840x2160)$') {
    $outputResolution = $savedResolution
}
if (-not $dlssWasSpecified -and $menu['BRAVICE_MENU_DLSS'] -in 'off', 'dlaa', 'quality', 'balanced', 'performance') { $Dlss = $menu['BRAVICE_MENU_DLSS'] }
$timesWanted = $FrameGenX
if (-not $frameGenWasSpecified -and $menu.Contains('BRAVICE_MENU_FRAMEGEN')) {
    # 0: off; 2 to 6: that many frames shown for each one rendered (1, from an older file: 2).
    $FrameGen = $menu['BRAVICE_MENU_FRAMEGEN'] -match '^[1-6]$'
}
if (-not $frameGenXWasSpecified -and $menu['BRAVICE_MENU_FRAMEGEN'] -match '^[2-6]$') { $timesWanted = [int]$menu['BRAVICE_MENU_FRAMEGEN'] }
if (-not $fgTypeWasSpecified -and $menu['BRAVICE_MENU_FG_TYPE'] -in 'auto', 'dlss', 'fsr') { $FgType = $menu['BRAVICE_MENU_FG_TYPE'] }
if ($menu['BRAVICE_MENU_FPS'] -match '^\d+$' -and [int]$menu['BRAVICE_MENU_FPS'] -ge 1 -and [int]$menu['BRAVICE_MENU_FPS'] -le 1000) { $fpsWanted = [int]$menu['BRAVICE_MENU_FPS'] }
$settings = @{
    # Submission and copy machinery
    BRAVICE_THIN = '1'; BRAVICE_JOIN_PARTS = '8'; BRAVICE_RELAY = '2'; BRAVICE_RELAY_COPY = '1'; BRAVICE_WIDE_BACK = '1'
    # test_Matport A/B (2026-11-28): card steps at stage 1 saved the 7 ms of planning but brought back
    # 26 ms a frame of waiting for flights (submitting thread 66 -> 83 ms, 15:27 run): stays at 2.
    BRAVICE_CARD_REHASH_RUNS = '1'; BRAVICE_JOIN_COPIES = '1'; BRAVICE_CARD_STEPS = '2'; BRAVICE_CARD_AWAKE = '1'
    BRAVICE_CARD_BUFFERS_MIN_KB = '64'; BRAVICE_INDIRECT_WINDOW = '1'; BRAVICE_INDIRECT_BATCH = '2'
    BRAVICE_UPLOAD_AHEAD = '1'; BRAVICE_SHOW_AFTER = '1'; BRAVICE_MAP_THREADS = '1'
    # Shader writes into big write-combined copies stay on the card (-5 ms a frame)
    BRAVICE_WC_NO_BACK = '1'; BRAVICE_WC_NO_BACK_MIN_KB = '1024'
    # The title's page-mapping copies kept without Windows views (no cutscene freezes at scene cuts)
    BRAVICE_SOFT_VIEWS = 'copies'
    # Textures: pool with no blocks made ahead, 16 ms a pass, no catch-up, levels not on demand (sharp).
    # (Matport 2026-12-01: on demand, auto, tried for an 8 GB card: everything showed black.)
    BRAVICE_TEXTURE_POOL = '1'; BRAVICE_RIPE_BLOCKS = '0'; BRAVICE_TEXTURE_NO_WAIT = '1'; BRAVICE_TEXTURE_CATCHUP = '0'
    BRAVICE_TEXTURE_STAGE_MS = '16'; BRAVICE_LEVELS_ON_DEMAND = '0'
    BRAVICE_PRELUDE_UPLOADS = '1'; BRAVICE_SHOW_NEW_LATER = '1'; BRAVICE_POOL_SMALL = '0'; BRAVICE_TABLED_REREAD = '1'
    BRAVICE_QUEUE_HOST_TEXTURES = '0'
    # Descriptor heaps' records
    BRAVICE_HEAP_SYNC_FIRST = '1'; BRAVICE_SYNC_IN_PLACE = '1'; BRAVICE_SPANS_QUICK = '1'; BRAVICE_SYNC_FINE = '1'
    BRAVICE_HEAP_SYNC_AT_SUBMIT = '1'
    # Matport FPS round 1 (2026-11-30, from eikkapine/victory-amd and its WAVE13-FPS survey). Each one
    # can be switched in the F1 menu (it is saved to bravice-settings.txt and applies at the next start).
    # Textures picked by index are not looked at again after their upload (upstream #3505: preparing
    # 44 -> 29 ms a frame on an RTX 4060 Laptop, no visible difference). Watch screens and water.
    # Reverted 2026-11-30 (the scenery broke again in play): rechecked as before. F1 -> TEXTURE RECHECK.
    BRAVICE_HEAP_RECHECK = '1'
    # Two presents may wait in the line, not one: the CPU prepares the next frame while the card draws
    # this one (the card stood idle ~17 ms a frame behind us). One frame more of input lag.
    BRAVICE_SUBMIT_FRAMES = '2'
    # Our helper threads above normal priority (Belobug: 8.6 -> 9.6 fps on a 6-core CPU).
    BRAVICE_HELPER_PRIORITY = '1'
    # At most 16 ms a frame waiting for a pipeline being made, not 500: no long freezes when a new
    # shader comes (a draw may be missing for a moment instead). Screen and compute passes keep theirs.
    # Reverted 2026-11-30 (the scenery broke again in play): 500 ms as before. F1 -> NEW SHADER WAIT.
    BRAVICE_PIPELINE_WAIT_MS = '500'
    # The relay does not land again pieces an earlier fetch already holds as they are.
    # Reverted 2026-11-30 (the scenery broke again in play): every landing as before. F1 -> SKIP UNCHANGED LANDINGS.
    BRAVICE_LAND_SKIP = '0'
    # Streamed textures looked at every frame, as before the victory-amd port (350 ms: F1 -> STREAMED TEXTURE LOOKS).
    BRAVICE_TEXTURE_LOOK_MS = '0'
    # The title's thread placement (console core numbers) left to Windows (upstream PR 3635).
    BRAVICE_TITLE_AFFINITY = 'ignore'
    # Streaming reads unpacked once are kept on the SSD (bravice/ssd-cache in LOCALAPPDATA, 16 GB at
    # most) and read from there next time, without unpacking them again on the CPU.
    BRAVICE_SSD_CACHE = '1'
    # Light without the title's ray tracing: an estimate of indirect light and of reflections
    # test_Matport (2026-11-28 13:11 run): faces went black in dim rooms, where little light comes
    # back from the surfaces the estimate starts from: 1.0 in place of 0.8, and the creases'
    # shade (eye sockets, the face's folds) at 0.6 of its strength in place of 1.0.
    BRAVICE_AMBIENT = '1.0'; BRAVICE_AMBIENT_AIR = '1.5'; BRAVICE_AMBIENT_SPECULAR = '1'
    BRAVICE_AMBIENT_SHADE = '0.6'
    # The title's two water light programs left out (5dc3b25986622949, 6f225b641c5b0708): from
    # the boat on they drew the dark square tiles on the sea of the 13:11 run, and cost about 15 ms
    # of the card a frame (README). The water is then a little darker and bluer.
    # Matport 2026-11-30: on again by default. The blocks came from the approximate form of these
    # 64-lane programs on 32-lane waves; they now take the exact paired form first
    # (BRAVICE_WAVE_EXACT, from the Belobug tree of 2026-11-29). F1 > WATER LIGHT OFF if they return
    # (BRAVICE_WATER_LIGHT=0; unset, as here, runs them).
    # Pixel programs keep the console's early depth test
    BRAVICE_EARLY_DEPTH = '1'
    # Left out: the decal heap's defragmentation (5.6 ms of GPU a frame) and the heat-haze pass (smeared blocks)
    BRAVICE_LEAVE_OUT = '02384a60fda6f2d0,731a39171b568298'
    # Pipelines the title makes are written down, so `bravice warm` can make them ahead
    BRAVICE_PIPELINE_BOOK = '1'
    # Memory stack (skornuta): unused texture slots given back, old allocators taken anew, small buffers packed
    BRAVICE_SLOT_EVICT = '1'
    BRAVICE_ALLOCATOR_TRIM = '1'
    BRAVICE_BUDGET_PACK = '1'
    # --- test_Matport: a 6-core CPU (Ryzen 5 3600, 12 threads), log of 2026-11-27 22:54 ---
    # New memory resident as it is made: 735,000 MakeResident calls took 434 s of a 24-minute run.
    BRAVICE_WAIT_RESIDENT = 'mapped'
    # The refreshes of a submission (about 8,000 a frame, 20-24 ms of the submitting thread, the
    # frame's critical path) run on the wide threads, 4 here by default; the timeline of 14:57 had
    # the list threads idle about a third of the frame meanwhile, waiting for that thread. 6.
    BRAVICE_WIDE_THREADS = '6'
    # Renderer port #1 (port.rs): the title's 174 MB graphics heap (its ring of constants, what the
    # skinning passes write) used in place, read and written by the card where the title has it, in
    # place of a host copy refreshed, compared and fetched back every frame (17 MB a frame in ~600
    # pieces, port.rs). The city's 54 MB a frame of refreshes (16:18 run) are the frame's cost.
    # OFF after the 17:25 city run: no copies of the heap, steadier picture, but ~18,000 constant
    # fills a frame read out of it on the CPU waited for flights: 134 ms a frame, 6 fps. Needs the
    # port's constant-buffer part (VIctory-NV-belobug's BRAVICE_PORT_CBV) first.
    # Measured (17:40 run): of ~13,000 such fills a frame only 4 % start on 256 bytes (the rest on
    # 16, the console's rule), so constant buffer views in place would spare few of them.
    # On again with the two switches below: the port's waits (17:25 run, 'title memory read'
    # 107 ms a frame) came from submissions refused because a fill read what a title copy at its
    # place in a list writes (0.93 a frame), each waiting for every flight to land.
    # OFF after the 18:08 run: the heap in place lives in system memory (no Resizable BAR, PCIe 3.0 x8),
    # so shaders read constants over the bus: card 97% busy, 91 ms a frame on the GPU (14 without), 5.6 fps vs 10.
    # BRAVICE_PORT_CONSTANTS = '1'
    # Such fills done on the card out of the bytes the copy reads, not the submission refused
    # (card_steps.rs: 9-14 ms a frame of waiting in the boat cutscene on an RTX 4070 SUPER).
    BRAVICE_PLACED_READS = '1'
    # A copy at its place only in the way of what stands behind it in the lists (card_steps.rs:
    # refused submissions stood 40-60 ms until the flights landed, run n19).
    BRAVICE_PLACED_ORDER = '1'
    # The title's write faults open a guarded block without waiting for the guards' lock (watch.rs
    # `unlocked`): in the city its threads waited 61-71 ms a frame for it, all threads ~140 ms
    # (diag run 18:47 of 2026-11-28, 397 faults a frame).
    # OFF after the 19:03 run: 8.9 fps, 116 ms/frame against 9.6 and 107 (18:15), same route.
    # BRAVICE_FAULT_UNLOCKED = '1'
    # Blocks the title writes again and again stay open 50 ms and are copied at each refresh,
    # without a fault or a change of protection (watch.rs `hot`): 487 blocks made read-only and
    # ~400 faults a frame in that run.
    # OFF after the 18:57 run: 65 MB copied a frame against 52, 8.6 fps against 9.6 (18:15).
    # BRAVICE_GUARD_HOT = '50'
    # Fills that read the port's memory done on the card from it (host/card_steps.rs `fill_holder`):
    # the one refusal left in the 17:50 run, 'no host copy holds all of it', 0.9 a frame, each
    # waiting 81-137 ms for every flight to land.
    # BRAVICE_PORT_FILLS = '1'
    # OFF after the 15:38 run: threads taking queued parts between their refreshes (shadow.rs
    # `wide_help`) changed nothing measurable: 0.63 ms of refresh per MB copied against 0.60.
    # BRAVICE_WIDE_HELP = '1'
    # The driver's background recompiling took about 2.5 cores all the time (VIctory-NV-belobug).
    BRAVICE_D3D12_BACKGROUND = '0'
    # Threads of ours: 8 translating + 8 pipeline workers + 4 wide + 3 landing on 12 hardware
    # threads, beside the title's own. Fewer, so the submitting thread and the title get cores.
    BRAVICE_PIPELINE_WORKERS = '4'
    BRAVICE_THIN_THREADS = '6'
    # Wave64 compute programs NVIDIA's 32-lane waves refuse run with two console lanes per card
    # lane (ported from VIctory-NV-belobug): 6b82bc7d22016cb5 and a10179ab7eda0dc3 were dropped
    # in every run of 2026-11-28 (926c46bab3b86bd6, the underwater picture, 2026.11.28.01 fixes
    # its own way; this is tried after that).
    BRAVICE_WAVE64_PAIRED = '1'
    # Colours pixel programs write that are NaN or infinite are written as 0: one such pixel,
    # spread by blur, the temporal passes and DLSS, flickers black on skin and clothes and rings
    # objects in the water (2026-11-28 12:04 run). The black-blob scrub of the older NVIDIA fork,
    # which did not come over to the foxhound base, in the translator.
    BRAVICE_COLOR_FINITE = '1'
    # A slot the title writes with another texture of the same dimension goes on showing the
    # old one until the new one is up (default 1: only the same texture moved or resized). In the
    # 12:04 run 2,875 such slots read zeros (black) meanwhile, frames at a time, as characters
    # moved. (251,255 changed dimension: those cannot show the old view and still read zeros.)
    BRAVICE_KEEP_SHOWN = '2'
    # From ProjectLeonida/mandy (b8bd37111, after kylepelham/El1xr): a guarded texture the guard saw no
    # write to, found as it was four looks running, is hashed one turn in 16. There, by turns of 4 s
    # standing: the submitting thread -2.6 to -2.9 ms a frame, no texture late or wrong. '0': every turn.
    BRAVICE_TEXTURE_HASH_BACKOFF = '1'
    # From ProjectLeonida/mandy (d27ba8b68, after gmanka/victory): a recording thread remembers which
    # window of title memory outside buffers answered its ask, while no window was let go. There, Series X,
    # RX 6800, by turns of 4 s: the frame -0.9 to -2.4 ms median. '0': looked up every time.
    BRAVICE_QUICK_FIND_WINDOWS = '1'
    # From ProjectLeonida/mandy (d367675c7): the spans of the heaps' buffer views are kept per copy as their
    # slots change, not made again from every slot at every pass. There, Series X, RX 6800, by turns of 4 s:
    # the frame -4.8 ms median walking, -3.7 driving. '0': made from every slot, as before.
    BRAVICE_INDEX_HEAP_SPANS = '1'
    # From ProjectLeonida/mandy (1d22590b9): a title copy or a copy at its place in a submission's steps forgets
    # only the copies refreshed ahead that it touches, not all of them (with the submission's one asking,
    # on by default). There, Series X, RX 6800, by turns of 4 s: the frame -2.2 ms median. '0': all, as before.
    BRAVICE_COPY_SCOPED = '1'
}
# Output size is independent of the Series S/X performance profile.
if ($outputResolution) {
    $settings.BRAVICE_OUTPUT_RESOLUTION = $outputResolution
    $settings.BRAVICE_NATIVE_1440P = '1'
}
if ($RenderResolution) {
    # The runtime checks that this fits the selected output and preserves its aspect ratio.
    $settings.BRAVICE_RENDER_RESOLUTION = $RenderResolution
}
if (-not $SeriesS) {
    if ($Res -eq '1080to1440') { $settings.BRAVICE_RENDER_1080P = '1' }
} else {
    # test_Matport: the room the texture queue keeps for render targets not made yet is sized for
    # Series X at 1440p (3,072 MB, given up once the targets hold half of it). On Series S the
    # targets level off at about 1.2 GB, never half: in the 13:23 run 1.9-2.9 GB stayed kept for
    # targets that never came and the queue said "no room, new textures wait" from the opening
    # cutscene to the end (faces and scenery late). 1,536 MB, given up 8 s after they settle.
    $settings.BRAVICE_CARD_ROOM_FOR_TARGETS_MB = '1536'
    $settings.BRAVICE_CARD_ROOM_FOR_TARGETS_SETTLE_MS = '8000'
    # 13:38 run (50 min, Series S): the card stood full (6.2 of 6.36 GB the system gave it) and the
    # texture queue said "no room" for most of the run, a few tens of MB short; card copies of title
    # buffers held about 966 MB of their 1,283 MB ceiling while the card was half idle. Capped at
    # 768 MB, so that textures (items that showed black or not at all) get the rest; buffers past it
    # are read from the PC's memory.
    # OFF after the 14:31-15:11 runs: with card copies of title buffers capped, the ones shaders
    # write stayed in the PC's memory and were snapshotted at every submission: 'submit: snapshots'
    # went from 0.0 to 17-18 ms a frame on the submitting thread, the frame's critical path.
    # $settings.BRAVICE_CARD_BUFFERS_MB = '768'
    # Back on with BRAVICE_CARD_ALL=1 (test 2026-11-28 16:0x): a copy past the cap gets its card
    # side in the PC's memory (shadow.rs `card_for`): it keeps two sides, so shaders' writes are
    # compared on the card and nothing is snapshotted, while the card's own memory goes to textures.
    # OFF after the 17:16 city run: waiting for flights 11 -> 31 ms, the submitting thread 101 -> 133
    # ms a frame, textures still short of room 60 % of the time, and white specks on floors.
    # $settings.BRAVICE_CARD_BUFFERS_MB = '768'
    # $settings.BRAVICE_CARD_ALL = '1'
    # 14:31 run, opening cutscene: 13,000-27,000 textures queued, up to 14,000 of them due, the
    # oldest waiting 90-200 frames (10-20 s) with room on the card: the pass stops at 16 ms a frame.
    # Catch-up on: while 1,024 or more are due the pass gets three times the time and bytes (48 ms),
    # so a scene's first textures drain in fewer frames; in play, with few due, nothing changes.
    $settings.BRAVICE_TEXTURE_CATCHUP = '1'
}
# Normal players get the already-built Windows executable from this project's
# rolling GitHub release. Rust/MSVC are only needed for a source or diagnostics build.
$bravice = Join-Path $repo "target\$Build\bravice.exe"
# Matport: a downloaded runtime of another release than runtime-tag.txt names (main's on the test
# branch, say) is fetched again. A runtime built here has no .tag file and is left alone.
$tagFile = Join-Path $repo 'runtime-tag.txt'
$wantedTag = if (Test-Path -LiteralPath $tagFile) { (Get-Content -LiteralPath $tagFile | Where-Object { $_.Trim() } | Select-Object -First 1).Trim() } else { 'latest-build' }
$haveTagFile = "$bravice.tag"
# Matport (2026-12-01): a runtime compiled here after a download (newer than the download's .tag)
# is this folder's own: its .tag goes, so it is not replaced by the published one. Until now a
# local build was swapped for latest-build at every start, and its fixes never ran.
if ((Test-Path -LiteralPath $haveTagFile) -and (Test-Path -LiteralPath $bravice) -and
    (Get-Item -LiteralPath $bravice).LastWriteTimeUtc -gt (Get-Item -LiteralPath $haveTagFile).LastWriteTimeUtc.AddSeconds(30)) {
    Remove-Item -LiteralPath $haveTagFile -Force -ErrorAction SilentlyContinue
}
if ($Build -eq 'release' -and (Test-Path -LiteralPath $haveTagFile) -and ((Get-Content -LiteralPath $haveTagFile -Raw).Trim() -ne $wantedTag)) {
    Write-Host "Atualizando o runtime para a versão $wantedTag ..."
    Remove-Item -LiteralPath $bravice -Force -ErrorAction SilentlyContinue
}
# Matport: a downloaded runtime is compared with the one published under the same tag (its SHA-256
# file, a few bytes) and fetched again when they differ, so players get each update with no step of
# their own. A runtime is taken as downloaded when it has a .tag file, or when nothing was ever built
# here (no target\release\.fingerprint). Offline or no answer in 8 s: the one there is used.
$builtHere = Test-Path -LiteralPath (Join-Path $repo "target\$Build\.fingerprint")
if ($Build -eq 'release' -and (Test-Path -LiteralPath $bravice) -and ((Test-Path -LiteralPath $haveTagFile) -or -not $builtHere)) {
    try {
        $api = "https://api.github.com/repos/0moonknight/BRAVIce_Nvidia_AMD/releases/tags/$wantedTag"
        $release = Invoke-RestMethod -Uri $api -Headers @{ 'User-Agent' = 'BRAVIce-Nvidia-AMD'; 'Accept' = 'application/vnd.github+json' } -TimeoutSec 8
        $shaAsset = $release.assets | Where-Object { $_.name -in 'bravice.exe.sha256','victory.exe.sha256' } | Select-Object -First 1
        # A release without a runtime (launcher and source only, v3.5.0 on) uses latest-build's
        # (get-bravice-binary.ps1 does the same): compared with that one.
        if (-not $shaAsset -and $wantedTag -ne 'latest-build') {
            $release = Invoke-RestMethod -Uri 'https://api.github.com/repos/0moonknight/BRAVIce_Nvidia_AMD/releases/tags/latest-build' -Headers @{ 'User-Agent' = 'BRAVIce-Nvidia-AMD'; 'Accept' = 'application/vnd.github+json' } -TimeoutSec 8
            $shaAsset = $release.assets | Where-Object { $_.name -in 'bravice.exe.sha256','victory.exe.sha256' } | Select-Object -First 1
        }
        if ($shaAsset) {
            $content = (Invoke-WebRequest -Uri $shaAsset.browser_download_url -UseBasicParsing -TimeoutSec 8).Content
            $text = if ($content -is [byte[]]) { [Text.Encoding]::ASCII.GetString($content) } else { [string]$content }
            if ($text -match '(?i)\b([0-9a-f]{64})\b') {
                $published = $Matches[1].ToUpperInvariant()
                $local = (Get-FileHash -LiteralPath $bravice -Algorithm SHA256).Hash.ToUpperInvariant()
                if ($published -ne $local) {
                    Write-Host 'Há uma versão nova do runtime: baixando e conferindo antes de abrir o jogo ...'
                    Remove-Item -LiteralPath $bravice -Force -ErrorAction SilentlyContinue
                }
            }
        }
    } catch {
        Write-Host 'Não foi possível conferir se há runtime novo (sem internet?): usando o que está aqui.'
    }
}
if (-not (Test-Path $bravice)) {
    if ($Build -eq 'release') {
        try {
            & (Join-Path $PSScriptRoot 'get-bravice-binary.ps1') -Destination $bravice
        } catch {
            Write-Warning "Could not download the prebuilt runtime: $($_.Exception.Message)"
        }
    }
    if (-not (Test-Path $bravice)) {
        if (-not (Get-Command cargo -ErrorAction SilentlyContinue)) {
            if ($Build -eq 'diag') {
                Write-Host 'The diagnostics build requires Rust 1.98.1 and Visual Studio Build Tools with Desktop development with C++.'
            } else {
                Write-Host 'The prebuilt runtime is not available right now. Check your internet connection and try again. Rust and Visual Studio Build Tools are only needed if you want to compile from source.'
            }
            return
        }
        Write-Host 'Building the layer from source (a few minutes the first time) ...'
        Push-Location $repo
        try {
            if ($Build -eq 'diag') { cargo build --locked --profile diag -p bravice --features diagnostics }
            else { cargo build --release --locked -p bravice }
        } finally { Pop-Location }
        if (-not (Test-Path $bravice)) { Write-Host "The build did not make $bravice."; return }
    }
}

# Matport: which maker's card runs the game (BRAVICE_GPU_VENDOR=nvidia|amd|intel forces it). Only a PC
# with no NVIDIA card is treated as AMD/Intel, so nothing changes where an NVIDIA card is present.
# AMD (tested 2026-11-30 on an RX 6900 XT, Xeon E5-2666 v3, 16 GB): DLSS cannot run there, and this
# layer's FSR 3 frame generation needs DLSS for the upscaling, so both stay off and Streamline is not
# loaded (it was, for nothing, and "FSR 3 frame generation stays off" was the result). The title's own
# upscaler is used. Series S 720p without DLSS gave the steadiest run there (9.3 fps median, no
# out-of-memory); Series X 1440p with 16 GB of RAM ran out of upload memory.
$gpuVendor = "$env:BRAVICE_GPU_VENDOR".Trim().ToLowerInvariant()
$gpuNames = @(Get-CimInstance Win32_VideoController -ErrorAction SilentlyContinue | ForEach-Object { "$($_.Name)" })
if ($gpuVendor -notin 'nvidia', 'amd', 'intel') {
    $gpuVendor = if ($gpuNames -match 'NVIDIA|GeForce|RTX|Quadro') { 'nvidia' }
                 elseif ($gpuNames -match 'AMD|Radeon') { 'amd' }
                 elseif ($gpuNames -match 'Intel.*Arc') { 'intel' }
                 else { 'nvidia' }
}
$ramGb = [math]::Round(((Get-CimInstance Win32_ComputerSystem -ErrorAction SilentlyContinue).TotalPhysicalMemory) / 1GB)
# Matport (2026-12-01): the commit limit (RAM and page files together). The title asks for about 36 GB
# of its own and the layer's copies come on top: 24 GB of RAM with a small page file stopped a minute
# into the world with "memory allocation of 6291456 bytes failed" (RX 7600). BRA VIce asks first.
$commitGb = [math]::Round(((Get-CimInstance Win32_OperatingSystem -ErrorAction SilentlyContinue).TotalVirtualMemorySize) / 1MB)
if ($commitGb -gt 0 -and $commitGb -lt 56) {
    Write-Warning ("Pouca memória virtual: {0} GB (RAM {1} GB + arquivo de paginação). O jogo precisa de cerca de 56 GB (recomendado 64): aumente o arquivo de paginação para {2} GB em Configurações avançadas do sistema > Desempenho > Avançado > Memória virtual, ou ele pode fechar ao entrar no mundo." -f $commitGb, $ramGb, [math]::Max(64 - $ramGb, 16))
}
# Matport (2026-12-01): frame generation runs on the upscaler's pass (DLSS, or FSR for PC on AMD and
# Intel): each upscaling notes the depth and motion vectors the generated frames are made from. Asked
# for with the upscaling off, it stayed off ("FRAME GEN OFF: FSR 3 NEEDS DLSS UPSCALING ON": an RTX
# 5070 on Series X, an RX 7600 on Series S). The upscaler then draws the scene at the size it had with
# it off: on Series X the picture's own (DLAA, or FSR's native AA); on Series S the game's 720 lines,
# which is Quality there (`play.rs` S_SIZES; DLAA would draw 1080). Nothing of the picture is given
# up, and frame generation runs.
if ($FrameGen -and $Dlss -eq 'off' -and ($gpuVendor -eq 'nvidia' -or "$env:BRAVICE_FSR_PC" -ne '0')) {
    $Dlss = if ($SeriesS) { 'quality' } else { 'dlaa' }
    Write-Host ("Geração de quadros pedida com DLSS/FSR desligado: ela precisa do upscaler, que fica em {0}, na mesma resolução de antes." -f $(if ($SeriesS) { 'Qualidade (720p, como o jogo)' } else { 'DLAA / FSR nativo' }))
}
if ($gpuVendor -ne 'nvidia') {
    # Matport (2026-12-01): on AMD and Intel the title's FidelityFX is served by AMD's FidelityFX for PC
    # (BRAVICE_FSR_PC=1, amd_fidelityfx_upscaler_dx12.dll): FSR 4 where the card and driver offer it
    # (RX 9000, and RX 6000/7000 with recent drivers), FSR 3.1 elsewhere. The quality chosen for DLSS in
    # the launcher is FSR's here (performance: half the size). With it, FSR 3 frame generation runs
    # without DLSS (the title's own upscaler, which stopped the title beside it, is never made).
    # BRAVICE_FSR_PC=0 in the environment keeps the title's own upscaler, as before.
    $fsrQuality = $Dlss
    # Older AMD/Intel menu files saved DLSS=off because this PC path did not exist yet.
    # On these cards, map that legacy value to FSR Quality; use BRAVICE_FSR_PC=0 to opt out.
    if ($fsrQuality -eq 'off' -and "$env:BRAVICE_FSR_PC" -ne '0') {
        $fsrQuality = 'quality'
        Write-Host 'AMD/Intel: configuração antiga "upscaler off" convertida para AMD FSR Quality.'
    }
    $wantFrameGen = $FrameGen
    $Dlss = 'off'; $FrameGen = $false; $FrameGenReady = $false
    $fx = if ($env:BRAVICE_FIDELITYFX_DIR) { $env:BRAVICE_FIDELITYFX_DIR } else { Join-Path $repo 'amd-sdk\FidelityFX\bin' }
    $usePc = "$env:BRAVICE_FSR_PC" -ne '0' -and $fsrQuality -ne 'off'
    $amdFiles = 'amd_fidelityfx_upscaler_dx12.dll', 'amd_fidelityfx_loader_dx12.dll', 'amd_fidelityfx_framegeneration_dx12.dll'
    if ($usePc -and @($amdFiles | Where-Object { -not (Test-Path -LiteralPath (Join-Path $fx $_)) }).Count -gt 0) {
        $fetchAmd = Join-Path $PSScriptRoot 'get-amd-fsr.ps1'
        if (Test-Path -LiteralPath $fetchAmd) {
            Write-Host 'Preparando os arquivos do AMD FSR 4 / 3.1 (repositório oficial da AMD) ...'
            try { & $fetchAmd -To $fx } catch { Write-Warning "Os arquivos do AMD FSR não puderam ser preparados: $($_.Exception.Message)" }
        }
    }
    if ($usePc -and (Test-Path -LiteralPath (Join-Path $fx 'amd_fidelityfx_upscaler_dx12.dll'))) {
        $settings.BRAVICE_FSR_PC = '1'
        $settings.BRAVICE_DLSS_MODE = if ($fsrQuality -eq 'dlaa') { 'dlaa' } else { $fsrQuality }
        $settings.BRAVICE_FIDELITYFX_DIR = $fx
        if ($wantFrameGen) {
            $settings.BRAVICE_FSR_FRAMEGEN = '1'; $settings.BRAVICE_FRAMEGEN_X = '2'
            # Frame generation's buffers take room on the card: a fifth of it is left them.
            $settings.BRAVICE_TEXTURE_ROOM_PERCENT = '80'
        }
        Write-Host ("Placa {0} detectada ({1}): upscale AMD FSR 4/3.1 ({2}){3}." -f $gpuVendor.ToUpperInvariant(), ($gpuNames -join ', '), $fsrQuality, $(if ($wantFrameGen) { ', geração de quadros FSR 2x' } else { '' }))
    } elseif ($fsrQuality -ne 'off' -or $wantFrameGen) {
        Write-Host ("Placa {0} detectada ({1}): sem os arquivos do AMD FSR, o jogo usa o upscaler dele e fica sem geração de quadros." -f $gpuVendor.ToUpperInvariant(), ($gpuNames -join ', '))
    }
    if (-not $SeriesS -and $ramGb -gt 0 -and $ramGb -le 16) {
        Write-Host "Com $ramGb GB de RAM, o perfil Series S foi o mais estável numa placa AMD (Series X 1440p ficou sem memória). Escolha Series S no lançador."
    }
}
$settings.BRAVICE_MENU_GPU = $gpuVendor

if ($Dlss -ne 'off') {
    # Check/fetch NVIDIA's official files on every normal game start. The fetcher is quick when
    # everything is already present; otherwise it downloads only what is missing and verifies
    # Authenticode signatures before the files can be used.
    $sl = if ($env:BRAVICE_STREAMLINE_DIR) { $env:BRAVICE_STREAMLINE_DIR } else { Join-Path $repo 'nvidia-sdk\Streamline\bin\x64' }
    if (-not $env:BRAVICE_STREAMLINE_DIR) {
        $fetchNvidia = Join-Path $PSScriptRoot 'get-nvidia-sdks.ps1'
        if (Test-Path -LiteralPath $fetchNvidia) {
            Write-Host "Checking NVIDIA DLSS files (official NVIDIA Streamline release) ..."
            try { & $fetchNvidia }
            catch { Write-Host "NVIDIA files could not be prepared: $($_.Exception.Message)" }
        } else {
            Write-Host "NVIDIA downloader not found: $fetchNvidia"
        }
    }
    $requiredNvidiaDlls = 'sl.interposer.dll', 'sl.common.dll', 'sl.dlss.dll', 'sl.dlss_g.dll', 'sl.reflex.dll', 'sl.pcl.dll', 'nvngx_dlss.dll', 'nvngx_dlssg.dll'
    $missingNvidiaDlls = @($requiredNvidiaDlls | Where-Object { -not (Test-Path -LiteralPath (Join-Path $sl $_)) })
    if ($missingNvidiaDlls.Count -eq 0) {
        $settings.BRAVICE_DLSS = '1'; $settings.BRAVICE_DLSS_MODE = $Dlss; $settings.BRAVICE_STREAMLINE_DIR = $sl
        if ($FrameGen) { $settings.BRAVICE_FRAMEGEN = '1'; $settings.BRAVICE_FRAMEGEN_X = [string]$timesWanted }
        elseif ($FrameGenReady -and -not $NoFrameGenReady) { $settings.BRAVICE_FRAMEGEN = '1'; $settings.BRAVICE_FRAMEGEN_X = '0' }   # ready, off
        # Frame generation takes 1.5 to 2 GB of the card's memory, which the layer otherwise fills with textures up
        # to nine tenths of its budget (on a 12 GB card it then ran out: no generated frames). On from the start, it
        # is left a fifth of the budget; ready but off, a little less is held back.
        if ($settings.BRAVICE_FRAMEGEN -eq '1') { $settings.BRAVICE_TEXTURE_ROOM_PERCENT = if ($FrameGen) { '80' } else { '86' } }
    } else {
        Write-Host ("NVIDIA DLSS unavailable: missing {0}. The game will start without DLSS/frame generation." -f ($missingNvidiaDlls -join ', '))
        if ($env:BRAVICE_STREAMLINE_DIR) { Write-Host "Check BRAVICE_STREAMLINE_DIR: $sl" }
    }
}
# AMD FSR 3 frame generation: made ready as DLSS Frame Generation is (on, or ready and off for the F1 menu).
# auto: the layer uses it only where DLSS Frame Generation does not run; fsr: DLSS Frame Generation is not asked.
if ($FgType -ne 'dlss' -and ($FrameGen -or ($FrameGenReady -and -not $NoFrameGenReady))) {
    $fx = if ($env:BRAVICE_FIDELITYFX_DIR) { $env:BRAVICE_FIDELITYFX_DIR } else { Join-Path $repo 'amd-sdk\FidelityFX\bin' }
    # Series X and Series S both support the FSR backend when DLSS upscaling is enabled.
    $settings.BRAVICE_FSR_FRAMEGEN = '1'; $settings.BRAVICE_FIDELITYFX_DIR = $fx
    if (-not (Test-Path (Join-Path $fx 'amd_fidelityfx_framegeneration_dx12.dll'))) {
        $gpuName = (Get-CimInstance Win32_VideoController -ErrorAction SilentlyContinue |
            Where-Object { $_.Name -match 'NVIDIA' } | Select-Object -First 1).Name
        # Auto uses FSR on RTX 20/30 (no native DLSS FG). Explicit FSR also supports RTX 40/50.
        $needsFsr = ($FgType -eq 'fsr') -or ($gpuName -match 'RTX\s*2[0-9]\d\d|RTX\s*3[0-9]\d\d')
        if ($needsFsr) {
            $fetchAmd = Join-Path $PSScriptRoot 'get-amd-fsr.ps1'
            if (Test-Path -LiteralPath $fetchAmd) {
                Write-Host 'Preparing AMD FidelityFX FSR 3 files from the official AMD repository ...'
                try { & $fetchAmd -To $fx }
                catch { Write-Warning "AMD FSR files could not be prepared: $($_.Exception.Message)" }
            }
        } else {
            Write-Host 'AMD FSR files are not needed for Auto on this GPU; DLSS Frame Generation is the selected backend.'
        }
    }
    if ($FgType -eq 'fsr') { $settings.Remove('BRAVICE_FRAMEGEN') }
    if (-not $settings.BRAVICE_FRAMEGEN_X) { $settings.BRAVICE_FRAMEGEN_X = if ($FrameGen) { [string]$timesWanted } else { '0' } }
    if (-not $settings.BRAVICE_TEXTURE_ROOM_PERCENT) { $settings.BRAVICE_TEXTURE_ROOM_PERCENT = if ($FrameGen) { '80' } else { '86' } }
}
if ($fpsWanted -gt 0) { $settings.BRAVICE_FRAME_INTERVAL_US = [string][int][math]::Round(1000000 / $fpsWanted) }
foreach ($k in $menu.Keys) {
    if ($k -like 'BRAVICE_MENU_*') { continue }
    if ($menu[$k]) { $settings[$k] = $menu[$k] } else { $settings.Remove($k) }
}
# A legacy F1 file may contain BRAVICE_FSR_PC=0/1 from a previous run. The explicit
# environment opt-out wins; otherwise AMD/Intel must keep the PC upscaler enabled.
if ($gpuVendor -ne 'nvidia') {
    if ("$env:BRAVICE_FSR_PC" -eq '0') {
        $settings.Remove('BRAVICE_FSR_PC')
        $settings.Remove('BRAVICE_FSR_FRAMEGEN')
    } elseif ($usePc -and (Test-Path -LiteralPath (Join-Path $fx 'amd_fidelityfx_upscaler_dx12.dll'))) {
        # (Only with AMD's upscaler there, as above: without it the PC path cannot run.)
        $settings.BRAVICE_FSR_PC = '1'
        $settings.BRAVICE_DLSS_MODE = if ($fsrQuality -eq 'dlaa') { 'dlaa' } else { $fsrQuality }
        $settings.BRAVICE_FIDELITYFX_DIR = $fx
    }
}
foreach ($k in $More.Keys) { $settings[$k] = $More[$k] }
if ($Cheats) { $settings.BRAVICE_CHEATS = '1' }
$console = if ($SeriesS) { 'series-s' } else { 'series-x' }
# For the menu: what it shows as the current choices, where it saves, and how it starts the game again
# (-More is not carried over a restart from the menu).
$settings.BRAVICE_MENU_CONSOLE = $console
$settings.BRAVICE_MENU_RES = $outputResolution
# (On AMD and Intel the row is FSR for PC's quality: recorded as 'off' before, the F1 menu showed the
# upscaling off and a restart from it came back without FSR, and so without frame generation.)
$settings.BRAVICE_MENU_DLSS = if ($settings.BRAVICE_DLSS -eq '1') { $Dlss } elseif ($settings.BRAVICE_FSR_PC -eq '1') { $fsrQuality } else { 'off' }
$settings.BRAVICE_MENU_S_RES = if ($SeriesS) {
    switch ($settings.BRAVICE_MENU_DLSS) {
        'dlaa' { '1080' }
        'quality' { '720' }
        'balanced' { '626' }
        'performance' { '540' }
        default { '720' }
    }
} else { '720' }
$settings.BRAVICE_MENU_FRAMEGEN = if ($settings.BRAVICE_FRAMEGEN -eq '1' -or $settings.BRAVICE_FSR_FRAMEGEN -eq '1') { [string]$settings.BRAVICE_FRAMEGEN_X } else { '0' }
$settings.BRAVICE_MENU_FG_TYPE = $FgType
$settings.BRAVICE_MENU_FPS = [string]$fpsWanted
$settings.BRAVICE_MENU_FILE = $menuFile
$settings.BRAVICE_MENU_PLAY = $MyInvocation.MyCommand.Path
$settings.BRAVICE_MENU_ARGS = "-Exe '$($Exe -replace "'", "''")' -Build $Build$(if ($FrameGenReady -and -not $NoFrameGenReady) { ' -FrameGenReady' })"

if (-not (Test-Path -LiteralPath $Exe)) { Write-Host "No $Exe."; return }
# Switches left over in this window are cleared; path settings stay (bravice.toml gives them otherwise).
$paths = 'BRAVICE_CONFIG', 'BRAVICE_GAME_DIR', 'BRAVICE_CACHE_DIR', 'BRAVICE_DATA_DIR', 'BRAVICE_STREAMLINE_DIR', 'BRAVICE_FIDELITYFX_DIR'
Get-ChildItem Env:BRAVICE_* -ErrorAction SilentlyContinue | Where-Object { $_.Name -notin $paths } | ForEach-Object { Remove-Item "Env:$($_.Name)" }
foreach ($k in $settings.Keys) { Set-Item "Env:$k" $settings[$k] }
if ($Warm) {
    $env:BRAVICE_HOST_WAVE = '32'
    Write-Host 'Making ahead the pipelines earlier runs drew with, with this start''s switches. Do not play meanwhile.'
    Push-Location $repo
    try { & $bravice warm --used } finally { Pop-Location }
    return
}

# Matport: one click on JOGAR is enough. The shaders are prepared before the game opens the first
# time for this layer build, this game, this graphics driver and these switches (the translations
# depend on them), and never again while those stay the same: a marker in the cache says so.
# -NoAutoPreload or BRAVICE_AUTO_PRELOAD=0 turns that off.
$preloadMarker = Join-Path $env:BRAVICE_CACHE_DIR 'matport-preload-ok.txt'
$preloadKey = ''
try {
    $driver = (Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}\0*' -ErrorAction SilentlyContinue |
        Where-Object { $_.DriverDesc } | ForEach-Object { "$($_.DriverDesc) $($_.DriverVersion)" }) -join '; '
    $layer = Get-Item -LiteralPath $bravice
    $game = Get-Item -LiteralPath $Exe
    $switchText = ($settings.GetEnumerator() | Where-Object { $_.Name -notmatch '^BRAVICE_(MENU_|CHEATS|FRAME_INTERVAL|MNK|FPS_LINE|DLSS|FRAMEGEN|FSR_|STREAMLINE|FIDELITYFX|TEXTURE_ROOM|LEVELS_ON_DEMAND|HEAP_RECHECK|SUBMIT_FRAMES|HELPER_PRIORITY|PIPELINE_WAIT|LAND_SKIP|TITLE_AFFINITY|WIDE_SPIN|THIN_THREADS|TEXTURE_LOOK|FILE_CACHE|LIST_UPLOAD_POOL|WARM_SPARE|TITLE_ASSERTS|SSD_CACHE)' } | Sort-Object Name | ForEach-Object { "$($_.Name)=$($_.Value)" }) -join ' '
    $preloadKey = "layer $($layer.Length) $($layer.LastWriteTimeUtc.Ticks) | game $($game.FullName) $($game.Length) | driver $driver | console $console | $switchText"
} catch { }
# A key that could not be made left the preparation out without a word (the game opened at once,
# stuttering, textures missing): without one it is made every start, as no marker can match it.
if (-not $preloadKey) { $preloadKey = "unknown $((Get-Date).Ticks)" }
$background = $false
# Matport: where the background preparation writes "made total" (the game's count and the launcher's bar read it).
$progressFile = Join-Path $env:LOCALAPPDATA 'bravice\prep-progress.txt'
Remove-Item -LiteralPath $progressFile -ErrorAction SilentlyContinue
$autoPreload = -not $NoAutoPreload -and $env:BRAVICE_AUTO_PRELOAD -ne '0' -and $preloadKey
$prepWhy = if ($preload) { 'asked for (-Preload)' } elseif (-not $autoPreload) { 'off (-NoAutoPreload or BRAVICE_AUTO_PRELOAD=0)' } else { '' }
if ($autoPreload -and -not $preload) {
    $done = if (Test-Path -LiteralPath $preloadMarker) { (Get-Content -LiteralPath $preloadMarker -Raw).Trim() } else { '' }
    # The pipelines the game made in a session are noted in the cache (known-*.bin) and made ahead by the
    # next preparation, before the game opens. With the marker standing, those noted after the last
    # preparation were left to be made while playing, session after session (stutter, things drawn late):
    # newer notes than the marker are prepared too, which takes seconds when little is new.
    $learned = $false
    if ($done -eq $preloadKey) {
        $markedAt = (Get-Item -LiteralPath $preloadMarker).LastWriteTimeUtc
        $learned = @('known-pipelines.bin', 'known-shaders.bin' | ForEach-Object { Join-Path $env:BRAVICE_CACHE_DIR "pipelines\$_" } |
            Where-Object { (Test-Path -LiteralPath $_) -and (Get-Item -LiteralPath $_).LastWriteTimeUtc -gt $markedAt }).Count -gt 0
    }
    $prepWhy = if (-not $done) { 'first preparation' } elseif ($done -ne $preloadKey) { 'new runtime, game, driver or switches' } elseif ($learned) { 'pipelines learned since the last preparation' } else { 'up to date' }
    if ($done -ne $preloadKey -or $learned) {
        # Prepared before the game opens (the launcher shows the steps on its bar), not beside it: beside
        # it the game opened with the shaders still being made and the launcher said "Shaders:
        # PREPARANDO" while it was played (2026-12-01). BRAVICE_PREP_BESIDE_GAME=1: beside it, as before.
        if ($prepBesideGame) {
            $background = $true
            Write-Host 'Primeira vez com esta versão, este driver ou estas opções: os shaders são preparados em segundo plano enquanto o jogo abre (a contagem aparece no canto inferior esquerdo).'
        } else {
            $preload = $true
            Write-Host $(if ($learned) { 'O jogo aprendeu pipelines novos na última sessão: eles são preparados antes de o jogo abrir.' } else { 'Primeira vez com esta versão, este driver ou estas opções: os shaders são preparados antes de o jogo abrir.' })
        }
    } else {
        Write-Host 'Shaders já preparados para esta versão: abrindo o jogo.'
    }
}

$logs = Join-Path $env:LOCALAPPDATA 'bravice\logs'; New-Item -ItemType Directory -Force $logs | Out-Null
$log = Join-Path $logs ('bravice-nvidia-{0:yyyyMMdd-HHmmss}.log' -f (Get-Date))
$writer = [IO.StreamWriter]::new($log, $false, [Text.UTF8Encoding]::new($false)); $writer.AutoFlush = $true
$writer.WriteLine("# console=$console build=$Build preload=$preload switches: " + (($settings.GetEnumerator() | Sort-Object Name | ForEach-Object { "$($_.Name)=$($_.Value)" }) -join ' '))
$writer.WriteLine("# shader preparation: $(if ($preload) { 'before the game' } elseif ($background) { 'beside the game' } else { 'none' }) ($prepWhy)")
Write-Host "Log: $log"
Push-Location $repo   # bravice.toml is read from here
try {
    if ($preload) {
        # With this start's switches (the translations depend on them); its lines go to the log too.
        Write-Host 'Preloading shaders before the game starts. This takes a while (see the lines below).'
        $began = Get-Date
        # (Split-Path -LiteralPath with -Parent: no such parameter set in Windows PowerShell 5.1.)
        & $bravice preload ([IO.Path]::GetDirectoryName($Exe)) 2>&1 | ForEach-Object { $line = "$_"; $writer.WriteLine("# preload: $line"); $line }
        $how = if ($LASTEXITCODE -eq 0) { 'done' } else { "ended with code $LASTEXITCODE" }
        if ($LASTEXITCODE -eq 0 -and $preloadKey) {
            try { New-Item -ItemType Directory -Force (Split-Path $preloadMarker) | Out-Null; Set-Content -LiteralPath $preloadMarker -Value $preloadKey -Encoding UTF8 } catch { }
        }
        $said = 'Preload {0} after {1:N1} min. Starting the game.' -f $how, ((Get-Date) - $began).TotalMinutes
        $writer.WriteLine("# $said"); Write-Host $said
    }
}
finally { Pop-Location }
# Matport: the first time, the preparation runs beside the game instead of before it, at idle
# priority and on few threads (the game comes first); warm-done.txt keeps what it made, so if the
# game closes before it ends, the next start goes on from there.
$prep = $null
if ($background) {
    $env:BRAVICE_PROGRESS_FILE = $progressFile
    Set-Content -LiteralPath $progressFile -Value '0 0' -Encoding ASCII -ErrorAction SilentlyContinue
    $prepLog = Join-Path $logs ('preparo-{0:yyyyMMdd-HHmmss}.log' -f (Get-Date))
    # Beside the game the library step is left to the game (it made the same pipelines the game
    # was making, at 6-10 fps); only the child process sees this.
    $env:BRAVICE_PREP_BESIDE = '1'
    try {
        $prep = Start-Process -FilePath $bravice -ArgumentList @('preload', "`"$([IO.Path]::GetDirectoryName($Exe))`"", '--jobs', '2') `
            -WorkingDirectory $repo -WindowStyle Hidden -PassThru -RedirectStandardOutput $prepLog -RedirectStandardError "$prepLog.err"
        Remove-Item Env:BRAVICE_PREP_BESIDE -ErrorAction SilentlyContinue
        $null = $prep.Handle   # (so ExitCode can be read after it ends)
        try { $prep.PriorityClass = 'Idle' } catch { }
        $writer.WriteLine("# preparing in the background (process $($prep.Id)), log $prepLog")
    } catch {
        Write-Host "Não foi possível preparar em segundo plano: $($_.Exception.Message)"
        $prep = $null
    }
}
Push-Location $repo
# test_Matport: every line still goes to the log file, but the window shows only what is not
# INFO (warnings, errors, the start's notices): at 3-10 frames a second the game writes some 40
# INFO lines of 300-900 characters a frame, and scrolling them through the terminal and
# ForEach-Object's script block cost the 6-core CPU time the game needs. A filter is also
# much cheaper per line than ForEach-Object in Windows PowerShell 5.1.
filter Write-GameLine {
    $line = "$_"
    $writer.WriteLine($line)
    # (The title ending itself: the player closed it. A crash ends without this line.)
    if ($line.Contains('ending the title')) { $script:titleEnded = $true }
    # (the level comes coloured: " INFO" then an escape code, or plain " INFO ")
    if ($line -cnotmatch ' INFO(\x1b|\s)') { $line }
}
$gameCode = 0
$titleEnded = $false
try {
    & $bravice run $Exe --console $console --execute 2>&1 | Write-GameLine
    $gameCode = $LASTEXITCODE
    # (The launcher tells the player when the game ended with an error code and not by itself.)
    "# game exited with code $gameCode$(if ($titleEnded) { ' (the title ended)' })" | Write-GameLine
}
finally {
    Pop-Location
    if ($prep) {
        if ($prep.HasExited) {
            if ($prep.ExitCode -eq 0 -and $preloadKey) {
                try { Set-Content -LiteralPath $preloadMarker -Value $preloadKey -Encoding UTF8 } catch { }
                $writer.WriteLine('# background preparation done')
            } else { $writer.WriteLine("# background preparation ended with code $($prep.ExitCode)") }
        } else {
            # The game closed first: stop it (and the processes it made); the next start goes on.
            & taskkill.exe /T /F /PID $prep.Id 2>&1 | Out-Null
            $writer.WriteLine('# background preparation stopped with the game; it goes on at the next start')
        }
        Remove-Item -LiteralPath $progressFile -ErrorAction SilentlyContinue
    }
    $writer.Dispose()
}
exit $gameCode
)][string]$RenderResolution,
    # DLSS Super Resolution in place of the title's upscaling; needs NVIDIA Streamline (README).
    [ValidateSet('off', 'dlaa', 'quality', 'balanced', 'performance')][string]$Dlss = 'quality',
    # DLSS Frame Generation (RTX 40 or later, hardware-accelerated GPU scheduling on); needs DLSS.
    [switch]$FrameGen,
    # Explicitly keep frame generation off, overriding a saved F1 setting.
    [switch]$NoFrameGen,
    # Frames shown for each one rendered with -FrameGen: 2 to 6 (more than 2 needs an RTX 50; the layer asks the
    # driver how many this card does and gives no more).
    [ValidateRange(2, 6)][int]$FrameGenX = 2,
    # Frame generation is made ready at every start with Streamline, on or off, so that the F1 menu switches it
    # and changes its amount while playing. Only with -FrameGenReady now: ready but off, Streamline's swap chain
    # held this PC's frames at 14 a second (20 without), so frame generation off is off unless asked.
    [switch]$FrameGenReady,
    # (The default now; still taken.)
    [switch]$NoFrameGenReady,
    # Which frame generation: auto (DLSS Frame Generation where it runs, else AMD's FSR 3), dlss, or fsr (FSR 3
    # even on an RTX 40/50; 2X only). FSR 3 needs AMD's FidelityFX DLLs (BRAVICE_FIDELITYFX_DIR, else
    # amd-sdk\FidelityFX\bin here, where Get-AMD-FSR.cmd puts them) and DLSS upscaling on both console profiles.
    [ValidateSet('auto', 'dlss', 'fsr')][string]$FgType = 'auto',
    # Frames begin every 1/Fps s whatever the title asks (it asks 1/30). 1000, the default: no cap, a frame
    # begins as soon as the last is done. 30: the title's own rate.
    [ValidateRange(1, 1000)][int]$Fps = 1000,
    # Every shader and the loading pipelines made first (`bravice preload`), then the game; the F1 menu's
    # PRELOAD SHADERS starts this again with it.
    [switch]$Preload,
    # Matport launcher's SHADERS button: the pipelines earlier runs drew with are made ahead, with this
    # start's switches set (the translations depend on them), then nothing else is started.
    [switch]$Warm,
    # Matport: the F11 mod menu's cheats (BRAVICE_CHEATS=1; off unless asked, the launcher's switch).
    [switch]$Cheats,
    # Matport: no automatic shader preparation before the first start of a build (see below).
    [switch]$NoAutoPreload,
    [hashtable]$More = @{}
)
$fgTypeWasSpecified = $PSBoundParameters.ContainsKey('FgType')
# Explicit launcher choices take precedence over saved F1 settings.
$dlssWasSpecified = $PSBoundParameters.ContainsKey('Dlss')
$seriesProfileWasSpecified = $PSBoundParameters.ContainsKey('SeriesS') -or $PSBoundParameters.ContainsKey('SeriesX')
$frameGenWasSpecified = $PSBoundParameters.ContainsKey('FrameGen') -or $PSBoundParameters.ContainsKey('NoFrameGen')
$frameGenXWasSpecified = $PSBoundParameters.ContainsKey('FrameGenX')
if ($NoFrameGen) { $FrameGen = $false }
if ($SeriesX) { $SeriesS = $false }
$repo = Split-Path $PSScriptRoot -Parent
# The runtime was VIctory before it was BRAVIce (2026-12-01). What an earlier version left keeps working:
# VICTORY_... switches set by hand count as BRAVICE_... (unless that one is set), the folder
# %LOCALAPPDATA%\victory (translated shaders, pipeline library, SSD cache, saves, logs) moves to
# %LOCALAPPDATA%\bravice before anything is written there, and victory-settings.txt (the F1 menu's
# choices) becomes bravice-settings.txt. bravice.exe does the same for what starts it another way.
foreach ($old in @(Get-ChildItem Env: | Where-Object { $_.Name -like 'VICTORY_?*' })) {
    $new = 'BRAVICE_' + $old.Name.Substring(8)
    if (-not (Test-Path "Env:$new")) { Set-Item "Env:$new" $old.Value }
}
# Renames only ([IO.Directory]::Move, [IO.File]::Move: instant on one drive), never a copy: Move-Item copied a
# folder file by file when its rename failed, and 270,000 translated shaders kept PLAY at "Preparando" for many
# minutes (2026-12-01). Into a folder that is there already, each entry it lacks; what cannot be renamed stays.
function Move-OldInto([string]$Old, [string]$New) {
    if (-not [IO.Directory]::Exists($Old)) { return }
    if (-not [IO.Directory]::Exists($New) -and -not [IO.File]::Exists($New)) {
        try { [IO.Directory]::Move($Old, $New); return } catch { }
        try { [void][IO.Directory]::CreateDirectory($New) } catch { return }
    }
    foreach ($file in [IO.Directory]::GetFiles($Old)) {
        $to = [IO.Path]::Combine($New, [IO.Path]::GetFileName($file))
        if (-not [IO.File]::Exists($to) -and -not [IO.Directory]::Exists($to)) { try { [IO.File]::Move($file, $to) } catch { } }
    }
    foreach ($dir in [IO.Directory]::GetDirectories($Old)) {
        Move-OldInto $dir ([IO.Path]::Combine($New, [IO.Path]::GetFileName($dir)))
    }
    try { [IO.Directory]::Delete($Old) } catch { }
}
$oldData = Join-Path $env:LOCALAPPDATA 'victory'
if ([IO.Directory]::Exists($oldData)) {
    Write-Host 'Moving the files of the earlier version (VIctory) to the BRAVIce folder...'
    Move-OldInto $oldData (Join-Path $env:LOCALAPPDATA 'bravice')
}
$oldMenu = Join-Path $repo 'victory-settings.txt'
if ((Test-Path -LiteralPath $oldMenu) -and -not (Test-Path -LiteralPath (Join-Path $repo 'bravice-settings.txt'))) {
    $text = [IO.File]::ReadAllText($oldMenu) -replace '(?m)^(\s*)VICTORY_', '$1BRAVICE_'
    [IO.File]::WriteAllText((Join-Path $repo 'bravice-settings.txt'), $text, (New-Object Text.UTF8Encoding $false))
    try { Remove-Item -LiteralPath $oldMenu -ErrorAction Stop } catch { }
}
# Portable: nothing of one PC is written in the files. The game's path comes from -Exe or game-path.txt
# (one line, made by the launcher), the game folder from it, the cache under %LOCALAPPDATA%.
$gamePathFile = Join-Path $repo 'game-path.txt'
if (-not $Exe -and (Test-Path -LiteralPath $gamePathFile)) {
    $Exe = (Get-Content -LiteralPath $gamePathFile | Where-Object { $_.Trim() } | Select-Object -First 1).Trim().Trim('"')
}
if (-not $Exe) { Write-Host "Where is the game? Give -Exe '...\game_scarlett_master.exe', or put that path in $gamePathFile."; return }
if (-not $env:BRAVICE_GAME_DIR) { $env:BRAVICE_GAME_DIR = [IO.Path]::GetDirectoryName($Exe) }
if (-not $env:BRAVICE_CACHE_DIR) { $env:BRAVICE_CACHE_DIR = Join-Path $env:LOCALAPPDATA 'bravice\cache-nv9' }# The F1 menu's "PRELOAD SHADERS" restarts this with -Preload (and BRAVICE_PRELOAD=1, read here before the
# switches below are cleared).
$preload = $Preload -or $env:BRAVICE_PRELOAD -eq '1'
# (Read before the switches are cleared below.)
$prepBesideGame = $env:BRAVICE_PREP_BESIDE_GAME -eq '1'
# What the F1 menu saved: its own choices (BRAVICE_MENU_...) stand in for this script's options, and its
# switches go over the settings below. An empty value unsets a switch.
$menuFile = Join-Path $repo 'bravice-settings.txt'
$menu = [ordered]@{}
if (Test-Path -LiteralPath $menuFile) {
    foreach ($line in Get-Content -LiteralPath $menuFile) {
        if ($line -match '^\s*(BRAVICE_[A-Z0-9_]+)\s*=(.*)$') { $menu[$Matches[1]] = $Matches[2].Trim() }
    }
}
$fpsWanted = $Fps
if (-not $seriesProfileWasSpecified -and $menu.Contains('BRAVICE_MENU_CONSOLE')) { $SeriesS = $menu['BRAVICE_MENU_CONSOLE'] -eq 'series-s' }
$savedResolution = $menu['BRAVICE_MENU_RES']
$legacyResolution = $savedResolution -in '1440', '1080to1440', '4k'
$legacySeriesSResolution = $savedResolution -eq 'series-s-1080'
if ($legacyResolution -and -not $SeriesS) { $Res = $savedResolution }
$outputResolution = if ($legacySeriesSResolution) {
    '1920x1080'
} elseif ($legacyResolution -and $SeriesS) {
    # Older Series S launcher files stored the inactive Series X choice here.
    '1920x1080'
} elseif ($SeriesS -and -not $PSBoundParameters.ContainsKey('Res') -and [string]::IsNullOrWhiteSpace($savedResolution)) {
    # Preserve the script's original Series S default when no output was selected.
    '1920x1080'
} else {
    switch ($Res) {
        '1440' { '2560x1440' }
        '1080to1440' { '2560x1440' }
        '4k' { '3840x2160' }
    }
}
if ($savedResolution -match '^(640x480|720x480|720x576|1280x720|1600x900|1920x1080|2560x1440|3840x2160)$') {
    $outputResolution = $savedResolution
}
if (-not $dlssWasSpecified -and $menu['BRAVICE_MENU_DLSS'] -in 'off', 'dlaa', 'quality', 'balanced', 'performance') { $Dlss = $menu['BRAVICE_MENU_DLSS'] }
$timesWanted = $FrameGenX
if (-not $frameGenWasSpecified -and $menu.Contains('BRAVICE_MENU_FRAMEGEN')) {
    # 0: off; 2 to 6: that many frames shown for each one rendered (1, from an older file: 2).
    $FrameGen = $menu['BRAVICE_MENU_FRAMEGEN'] -match '^[1-6]$'
}
if (-not $frameGenXWasSpecified -and $menu['BRAVICE_MENU_FRAMEGEN'] -match '^[2-6]$') { $timesWanted = [int]$menu['BRAVICE_MENU_FRAMEGEN'] }
if (-not $fgTypeWasSpecified -and $menu['BRAVICE_MENU_FG_TYPE'] -in 'auto', 'dlss', 'fsr') { $FgType = $menu['BRAVICE_MENU_FG_TYPE'] }
if ($menu['BRAVICE_MENU_FPS'] -match '^\d+$' -and [int]$menu['BRAVICE_MENU_FPS'] -ge 1 -and [int]$menu['BRAVICE_MENU_FPS'] -le 1000) { $fpsWanted = [int]$menu['BRAVICE_MENU_FPS'] }
$settings = @{
    # Submission and copy machinery
    BRAVICE_THIN = '1'; BRAVICE_JOIN_PARTS = '8'; BRAVICE_RELAY = '2'; BRAVICE_RELAY_COPY = '1'; BRAVICE_WIDE_BACK = '1'
    # test_Matport A/B (2026-11-28): card steps at stage 1 saved the 7 ms of planning but brought back
    # 26 ms a frame of waiting for flights (submitting thread 66 -> 83 ms, 15:27 run): stays at 2.
    BRAVICE_CARD_REHASH_RUNS = '1'; BRAVICE_JOIN_COPIES = '1'; BRAVICE_CARD_STEPS = '2'; BRAVICE_CARD_AWAKE = '1'
    BRAVICE_CARD_BUFFERS_MIN_KB = '64'; BRAVICE_INDIRECT_WINDOW = '1'; BRAVICE_INDIRECT_BATCH = '2'
    BRAVICE_UPLOAD_AHEAD = '1'; BRAVICE_SHOW_AFTER = '1'; BRAVICE_MAP_THREADS = '1'
    # Shader writes into big write-combined copies stay on the card (-5 ms a frame)
    BRAVICE_WC_NO_BACK = '1'; BRAVICE_WC_NO_BACK_MIN_KB = '1024'
    # The title's page-mapping copies kept without Windows views (no cutscene freezes at scene cuts)
    BRAVICE_SOFT_VIEWS = 'copies'
    # Textures: pool with no blocks made ahead, 16 ms a pass, no catch-up, levels not on demand (sharp).
    # (Matport 2026-12-01: on demand, auto, tried for an 8 GB card: everything showed black.)
    BRAVICE_TEXTURE_POOL = '1'; BRAVICE_RIPE_BLOCKS = '0'; BRAVICE_TEXTURE_NO_WAIT = '1'; BRAVICE_TEXTURE_CATCHUP = '0'
    BRAVICE_TEXTURE_STAGE_MS = '16'; BRAVICE_LEVELS_ON_DEMAND = '0'
    BRAVICE_PRELUDE_UPLOADS = '1'; BRAVICE_SHOW_NEW_LATER = '1'; BRAVICE_POOL_SMALL = '0'; BRAVICE_TABLED_REREAD = '1'
    BRAVICE_QUEUE_HOST_TEXTURES = '0'
    # Descriptor heaps' records
    BRAVICE_HEAP_SYNC_FIRST = '1'; BRAVICE_SYNC_IN_PLACE = '1'; BRAVICE_SPANS_QUICK = '1'; BRAVICE_SYNC_FINE = '1'
    BRAVICE_HEAP_SYNC_AT_SUBMIT = '1'
    # Matport FPS round 1 (2026-11-30, from eikkapine/victory-amd and its WAVE13-FPS survey). Each one
    # can be switched in the F1 menu (it is saved to bravice-settings.txt and applies at the next start).
    # Textures picked by index are not looked at again after their upload (upstream #3505: preparing
    # 44 -> 29 ms a frame on an RTX 4060 Laptop, no visible difference). Watch screens and water.
    # Reverted 2026-11-30 (the scenery broke again in play): rechecked as before. F1 -> TEXTURE RECHECK.
    BRAVICE_HEAP_RECHECK = '1'
    # Two presents may wait in the line, not one: the CPU prepares the next frame while the card draws
    # this one (the card stood idle ~17 ms a frame behind us). One frame more of input lag.
    BRAVICE_SUBMIT_FRAMES = '2'
    # Our helper threads above normal priority (Belobug: 8.6 -> 9.6 fps on a 6-core CPU).
    BRAVICE_HELPER_PRIORITY = '1'
    # At most 16 ms a frame waiting for a pipeline being made, not 500: no long freezes when a new
    # shader comes (a draw may be missing for a moment instead). Screen and compute passes keep theirs.
    # Reverted 2026-11-30 (the scenery broke again in play): 500 ms as before. F1 -> NEW SHADER WAIT.
    BRAVICE_PIPELINE_WAIT_MS = '500'
    # The relay does not land again pieces an earlier fetch already holds as they are.
    # Reverted 2026-11-30 (the scenery broke again in play): every landing as before. F1 -> SKIP UNCHANGED LANDINGS.
    BRAVICE_LAND_SKIP = '0'
    # Streamed textures looked at every frame, as before the victory-amd port (350 ms: F1 -> STREAMED TEXTURE LOOKS).
    BRAVICE_TEXTURE_LOOK_MS = '0'
    # The title's thread placement (console core numbers) left to Windows (upstream PR 3635).
    BRAVICE_TITLE_AFFINITY = 'ignore'
    # Streaming reads unpacked once are kept on the SSD (bravice/ssd-cache in LOCALAPPDATA, 16 GB at
    # most) and read from there next time, without unpacking them again on the CPU.
    BRAVICE_SSD_CACHE = '1'
    # Light without the title's ray tracing: an estimate of indirect light and of reflections
    # test_Matport (2026-11-28 13:11 run): faces went black in dim rooms, where little light comes
    # back from the surfaces the estimate starts from: 1.0 in place of 0.8, and the creases'
    # shade (eye sockets, the face's folds) at 0.6 of its strength in place of 1.0.
    BRAVICE_AMBIENT = '1.0'; BRAVICE_AMBIENT_AIR = '1.5'; BRAVICE_AMBIENT_SPECULAR = '1'
    BRAVICE_AMBIENT_SHADE = '0.6'
    # The title's two water light programs left out (5dc3b25986622949, 6f225b641c5b0708): from
    # the boat on they drew the dark square tiles on the sea of the 13:11 run, and cost about 15 ms
    # of the card a frame (README). The water is then a little darker and bluer.
    # Matport 2026-11-30: on again by default. The blocks came from the approximate form of these
    # 64-lane programs on 32-lane waves; they now take the exact paired form first
    # (BRAVICE_WAVE_EXACT, from the Belobug tree of 2026-11-29). F1 > WATER LIGHT OFF if they return
    # (BRAVICE_WATER_LIGHT=0; unset, as here, runs them).
    # Pixel programs keep the console's early depth test
    BRAVICE_EARLY_DEPTH = '1'
    # Left out: the decal heap's defragmentation (5.6 ms of GPU a frame) and the heat-haze pass (smeared blocks)
    BRAVICE_LEAVE_OUT = '02384a60fda6f2d0,731a39171b568298'
    # Pipelines the title makes are written down, so `bravice warm` can make them ahead
    BRAVICE_PIPELINE_BOOK = '1'
    # Memory stack (skornuta): unused texture slots given back, old allocators taken anew, small buffers packed
    BRAVICE_SLOT_EVICT = '1'
    BRAVICE_ALLOCATOR_TRIM = '1'
    BRAVICE_BUDGET_PACK = '1'
    # --- test_Matport: a 6-core CPU (Ryzen 5 3600, 12 threads), log of 2026-11-27 22:54 ---
    # New memory resident as it is made: 735,000 MakeResident calls took 434 s of a 24-minute run.
    BRAVICE_WAIT_RESIDENT = 'mapped'
    # The refreshes of a submission (about 8,000 a frame, 20-24 ms of the submitting thread, the
    # frame's critical path) run on the wide threads, 4 here by default; the timeline of 14:57 had
    # the list threads idle about a third of the frame meanwhile, waiting for that thread. 6.
    BRAVICE_WIDE_THREADS = '6'
    # Renderer port #1 (port.rs): the title's 174 MB graphics heap (its ring of constants, what the
    # skinning passes write) used in place, read and written by the card where the title has it, in
    # place of a host copy refreshed, compared and fetched back every frame (17 MB a frame in ~600
    # pieces, port.rs). The city's 54 MB a frame of refreshes (16:18 run) are the frame's cost.
    # OFF after the 17:25 city run: no copies of the heap, steadier picture, but ~18,000 constant
    # fills a frame read out of it on the CPU waited for flights: 134 ms a frame, 6 fps. Needs the
    # port's constant-buffer part (VIctory-NV-belobug's BRAVICE_PORT_CBV) first.
    # Measured (17:40 run): of ~13,000 such fills a frame only 4 % start on 256 bytes (the rest on
    # 16, the console's rule), so constant buffer views in place would spare few of them.
    # On again with the two switches below: the port's waits (17:25 run, 'title memory read'
    # 107 ms a frame) came from submissions refused because a fill read what a title copy at its
    # place in a list writes (0.93 a frame), each waiting for every flight to land.
    # OFF after the 18:08 run: the heap in place lives in system memory (no Resizable BAR, PCIe 3.0 x8),
    # so shaders read constants over the bus: card 97% busy, 91 ms a frame on the GPU (14 without), 5.6 fps vs 10.
    # BRAVICE_PORT_CONSTANTS = '1'
    # Such fills done on the card out of the bytes the copy reads, not the submission refused
    # (card_steps.rs: 9-14 ms a frame of waiting in the boat cutscene on an RTX 4070 SUPER).
    BRAVICE_PLACED_READS = '1'
    # A copy at its place only in the way of what stands behind it in the lists (card_steps.rs:
    # refused submissions stood 40-60 ms until the flights landed, run n19).
    BRAVICE_PLACED_ORDER = '1'
    # The title's write faults open a guarded block without waiting for the guards' lock (watch.rs
    # `unlocked`): in the city its threads waited 61-71 ms a frame for it, all threads ~140 ms
    # (diag run 18:47 of 2026-11-28, 397 faults a frame).
    # OFF after the 19:03 run: 8.9 fps, 116 ms/frame against 9.6 and 107 (18:15), same route.
    # BRAVICE_FAULT_UNLOCKED = '1'
    # Blocks the title writes again and again stay open 50 ms and are copied at each refresh,
    # without a fault or a change of protection (watch.rs `hot`): 487 blocks made read-only and
    # ~400 faults a frame in that run.
    # OFF after the 18:57 run: 65 MB copied a frame against 52, 8.6 fps against 9.6 (18:15).
    # BRAVICE_GUARD_HOT = '50'
    # Fills that read the port's memory done on the card from it (host/card_steps.rs `fill_holder`):
    # the one refusal left in the 17:50 run, 'no host copy holds all of it', 0.9 a frame, each
    # waiting 81-137 ms for every flight to land.
    # BRAVICE_PORT_FILLS = '1'
    # OFF after the 15:38 run: threads taking queued parts between their refreshes (shadow.rs
    # `wide_help`) changed nothing measurable: 0.63 ms of refresh per MB copied against 0.60.
    # BRAVICE_WIDE_HELP = '1'
    # The driver's background recompiling took about 2.5 cores all the time (VIctory-NV-belobug).
    BRAVICE_D3D12_BACKGROUND = '0'
    # Threads of ours: 8 translating + 8 pipeline workers + 4 wide + 3 landing on 12 hardware
    # threads, beside the title's own. Fewer, so the submitting thread and the title get cores.
    BRAVICE_PIPELINE_WORKERS = '4'
    BRAVICE_THIN_THREADS = '6'
    # Wave64 compute programs NVIDIA's 32-lane waves refuse run with two console lanes per card
    # lane (ported from VIctory-NV-belobug): 6b82bc7d22016cb5 and a10179ab7eda0dc3 were dropped
    # in every run of 2026-11-28 (926c46bab3b86bd6, the underwater picture, 2026.11.28.01 fixes
    # its own way; this is tried after that).
    BRAVICE_WAVE64_PAIRED = '1'
    # Colours pixel programs write that are NaN or infinite are written as 0: one such pixel,
    # spread by blur, the temporal passes and DLSS, flickers black on skin and clothes and rings
    # objects in the water (2026-11-28 12:04 run). The black-blob scrub of the older NVIDIA fork,
    # which did not come over to the foxhound base, in the translator.
    BRAVICE_COLOR_FINITE = '1'
    # A slot the title writes with another texture of the same dimension goes on showing the
    # old one until the new one is up (default 1: only the same texture moved or resized). In the
    # 12:04 run 2,875 such slots read zeros (black) meanwhile, frames at a time, as characters
    # moved. (251,255 changed dimension: those cannot show the old view and still read zeros.)
    BRAVICE_KEEP_SHOWN = '2'
    # From ProjectLeonida/mandy (b8bd37111, after kylepelham/El1xr): a guarded texture the guard saw no
    # write to, found as it was four looks running, is hashed one turn in 16. There, by turns of 4 s
    # standing: the submitting thread -2.6 to -2.9 ms a frame, no texture late or wrong. '0': every turn.
    BRAVICE_TEXTURE_HASH_BACKOFF = '1'
    # From ProjectLeonida/mandy (d27ba8b68, after gmanka/victory): a recording thread remembers which
    # window of title memory outside buffers answered its ask, while no window was let go. There, Series X,
    # RX 6800, by turns of 4 s: the frame -0.9 to -2.4 ms median. '0': looked up every time.
    BRAVICE_QUICK_FIND_WINDOWS = '1'
    # From ProjectLeonida/mandy (d367675c7): the spans of the heaps' buffer views are kept per copy as their
    # slots change, not made again from every slot at every pass. There, Series X, RX 6800, by turns of 4 s:
    # the frame -4.8 ms median walking, -3.7 driving. '0': made from every slot, as before.
    BRAVICE_INDEX_HEAP_SPANS = '1'
    # From ProjectLeonida/mandy (1d22590b9): a title copy or a copy at its place in a submission's steps forgets
    # only the copies refreshed ahead that it touches, not all of them (with the submission's one asking,
    # on by default). There, Series X, RX 6800, by turns of 4 s: the frame -2.2 ms median. '0': all, as before.
    BRAVICE_COPY_SCOPED = '1'
}
# Output size is independent of the Series S/X performance profile.
if ($outputResolution) {
    $settings.BRAVICE_OUTPUT_RESOLUTION = $outputResolution
    $settings.BRAVICE_NATIVE_1440P = '1'
}
if (-not $SeriesS) {
    if ($Res -eq '1080to1440') { $settings.BRAVICE_RENDER_1080P = '1' }
} else {
    # test_Matport: the room the texture queue keeps for render targets not made yet is sized for
    # Series X at 1440p (3,072 MB, given up once the targets hold half of it). On Series S the
    # targets level off at about 1.2 GB, never half: in the 13:23 run 1.9-2.9 GB stayed kept for
    # targets that never came and the queue said "no room, new textures wait" from the opening
    # cutscene to the end (faces and scenery late). 1,536 MB, given up 8 s after they settle.
    $settings.BRAVICE_CARD_ROOM_FOR_TARGETS_MB = '1536'
    $settings.BRAVICE_CARD_ROOM_FOR_TARGETS_SETTLE_MS = '8000'
    # 13:38 run (50 min, Series S): the card stood full (6.2 of 6.36 GB the system gave it) and the
    # texture queue said "no room" for most of the run, a few tens of MB short; card copies of title
    # buffers held about 966 MB of their 1,283 MB ceiling while the card was half idle. Capped at
    # 768 MB, so that textures (items that showed black or not at all) get the rest; buffers past it
    # are read from the PC's memory.
    # OFF after the 14:31-15:11 runs: with card copies of title buffers capped, the ones shaders
    # write stayed in the PC's memory and were snapshotted at every submission: 'submit: snapshots'
    # went from 0.0 to 17-18 ms a frame on the submitting thread, the frame's critical path.
    # $settings.BRAVICE_CARD_BUFFERS_MB = '768'
    # Back on with BRAVICE_CARD_ALL=1 (test 2026-11-28 16:0x): a copy past the cap gets its card
    # side in the PC's memory (shadow.rs `card_for`): it keeps two sides, so shaders' writes are
    # compared on the card and nothing is snapshotted, while the card's own memory goes to textures.
    # OFF after the 17:16 city run: waiting for flights 11 -> 31 ms, the submitting thread 101 -> 133
    # ms a frame, textures still short of room 60 % of the time, and white specks on floors.
    # $settings.BRAVICE_CARD_BUFFERS_MB = '768'
    # $settings.BRAVICE_CARD_ALL = '1'
    # 14:31 run, opening cutscene: 13,000-27,000 textures queued, up to 14,000 of them due, the
    # oldest waiting 90-200 frames (10-20 s) with room on the card: the pass stops at 16 ms a frame.
    # Catch-up on: while 1,024 or more are due the pass gets three times the time and bytes (48 ms),
    # so a scene's first textures drain in fewer frames; in play, with few due, nothing changes.
    $settings.BRAVICE_TEXTURE_CATCHUP = '1'
}
# Normal players get the already-built Windows executable from this project's
# rolling GitHub release. Rust/MSVC are only needed for a source or diagnostics build.
$bravice = Join-Path $repo "target\$Build\bravice.exe"
# Matport: a downloaded runtime of another release than runtime-tag.txt names (main's on the test
# branch, say) is fetched again. A runtime built here has no .tag file and is left alone.
$tagFile = Join-Path $repo 'runtime-tag.txt'
$wantedTag = if (Test-Path -LiteralPath $tagFile) { (Get-Content -LiteralPath $tagFile | Where-Object { $_.Trim() } | Select-Object -First 1).Trim() } else { 'latest-build' }
$haveTagFile = "$bravice.tag"
# Matport (2026-12-01): a runtime compiled here after a download (newer than the download's .tag)
# is this folder's own: its .tag goes, so it is not replaced by the published one. Until now a
# local build was swapped for latest-build at every start, and its fixes never ran.
if ((Test-Path -LiteralPath $haveTagFile) -and (Test-Path -LiteralPath $bravice) -and
    (Get-Item -LiteralPath $bravice).LastWriteTimeUtc -gt (Get-Item -LiteralPath $haveTagFile).LastWriteTimeUtc.AddSeconds(30)) {
    Remove-Item -LiteralPath $haveTagFile -Force -ErrorAction SilentlyContinue
}
if ($Build -eq 'release' -and (Test-Path -LiteralPath $haveTagFile) -and ((Get-Content -LiteralPath $haveTagFile -Raw).Trim() -ne $wantedTag)) {
    Write-Host "Atualizando o runtime para a versão $wantedTag ..."
    Remove-Item -LiteralPath $bravice -Force -ErrorAction SilentlyContinue
}
# Matport: a downloaded runtime is compared with the one published under the same tag (its SHA-256
# file, a few bytes) and fetched again when they differ, so players get each update with no step of
# their own. A runtime is taken as downloaded when it has a .tag file, or when nothing was ever built
# here (no target\release\.fingerprint). Offline or no answer in 8 s: the one there is used.
$builtHere = Test-Path -LiteralPath (Join-Path $repo "target\$Build\.fingerprint")
if ($Build -eq 'release' -and (Test-Path -LiteralPath $bravice) -and ((Test-Path -LiteralPath $haveTagFile) -or -not $builtHere)) {
    try {
        $api = "https://api.github.com/repos/0moonknight/BRAVIce_Nvidia_AMD/releases/tags/$wantedTag"
        $release = Invoke-RestMethod -Uri $api -Headers @{ 'User-Agent' = 'BRAVIce-Nvidia-AMD'; 'Accept' = 'application/vnd.github+json' } -TimeoutSec 8
        $shaAsset = $release.assets | Where-Object { $_.name -in 'bravice.exe.sha256','victory.exe.sha256' } | Select-Object -First 1
        # A release without a runtime (launcher and source only, v3.5.0 on) uses latest-build's
        # (get-bravice-binary.ps1 does the same): compared with that one.
        if (-not $shaAsset -and $wantedTag -ne 'latest-build') {
            $release = Invoke-RestMethod -Uri 'https://api.github.com/repos/0moonknight/BRAVIce_Nvidia_AMD/releases/tags/latest-build' -Headers @{ 'User-Agent' = 'BRAVIce-Nvidia-AMD'; 'Accept' = 'application/vnd.github+json' } -TimeoutSec 8
            $shaAsset = $release.assets | Where-Object { $_.name -in 'bravice.exe.sha256','victory.exe.sha256' } | Select-Object -First 1
        }
        if ($shaAsset) {
            $content = (Invoke-WebRequest -Uri $shaAsset.browser_download_url -UseBasicParsing -TimeoutSec 8).Content
            $text = if ($content -is [byte[]]) { [Text.Encoding]::ASCII.GetString($content) } else { [string]$content }
            if ($text -match '(?i)\b([0-9a-f]{64})\b') {
                $published = $Matches[1].ToUpperInvariant()
                $local = (Get-FileHash -LiteralPath $bravice -Algorithm SHA256).Hash.ToUpperInvariant()
                if ($published -ne $local) {
                    Write-Host 'Há uma versão nova do runtime: baixando e conferindo antes de abrir o jogo ...'
                    Remove-Item -LiteralPath $bravice -Force -ErrorAction SilentlyContinue
                }
            }
        }
    } catch {
        Write-Host 'Não foi possível conferir se há runtime novo (sem internet?): usando o que está aqui.'
    }
}
if (-not (Test-Path $bravice)) {
    if ($Build -eq 'release') {
        try {
            & (Join-Path $PSScriptRoot 'get-bravice-binary.ps1') -Destination $bravice
        } catch {
            Write-Warning "Could not download the prebuilt runtime: $($_.Exception.Message)"
        }
    }
    if (-not (Test-Path $bravice)) {
        if (-not (Get-Command cargo -ErrorAction SilentlyContinue)) {
            if ($Build -eq 'diag') {
                Write-Host 'The diagnostics build requires Rust 1.98.1 and Visual Studio Build Tools with Desktop development with C++.'
            } else {
                Write-Host 'The prebuilt runtime is not available right now. Check your internet connection and try again. Rust and Visual Studio Build Tools are only needed if you want to compile from source.'
            }
            return
        }
        Write-Host 'Building the layer from source (a few minutes the first time) ...'
        Push-Location $repo
        try {
            if ($Build -eq 'diag') { cargo build --locked --profile diag -p bravice --features diagnostics }
            else { cargo build --release --locked -p bravice }
        } finally { Pop-Location }
        if (-not (Test-Path $bravice)) { Write-Host "The build did not make $bravice."; return }
    }
}

# Matport: which maker's card runs the game (BRAVICE_GPU_VENDOR=nvidia|amd|intel forces it). Only a PC
# with no NVIDIA card is treated as AMD/Intel, so nothing changes where an NVIDIA card is present.
# AMD (tested 2026-11-30 on an RX 6900 XT, Xeon E5-2666 v3, 16 GB): DLSS cannot run there, and this
# layer's FSR 3 frame generation needs DLSS for the upscaling, so both stay off and Streamline is not
# loaded (it was, for nothing, and "FSR 3 frame generation stays off" was the result). The title's own
# upscaler is used. Series S 720p without DLSS gave the steadiest run there (9.3 fps median, no
# out-of-memory); Series X 1440p with 16 GB of RAM ran out of upload memory.
$gpuVendor = "$env:BRAVICE_GPU_VENDOR".Trim().ToLowerInvariant()
$gpuNames = @(Get-CimInstance Win32_VideoController -ErrorAction SilentlyContinue | ForEach-Object { "$($_.Name)" })
if ($gpuVendor -notin 'nvidia', 'amd', 'intel') {
    $gpuVendor = if ($gpuNames -match 'NVIDIA|GeForce|RTX|Quadro') { 'nvidia' }
                 elseif ($gpuNames -match 'AMD|Radeon') { 'amd' }
                 elseif ($gpuNames -match 'Intel.*Arc') { 'intel' }
                 else { 'nvidia' }
}
$ramGb = [math]::Round(((Get-CimInstance Win32_ComputerSystem -ErrorAction SilentlyContinue).TotalPhysicalMemory) / 1GB)
# Matport (2026-12-01): the commit limit (RAM and page files together). The title asks for about 36 GB
# of its own and the layer's copies come on top: 24 GB of RAM with a small page file stopped a minute
# into the world with "memory allocation of 6291456 bytes failed" (RX 7600). BRA VIce asks first.
$commitGb = [math]::Round(((Get-CimInstance Win32_OperatingSystem -ErrorAction SilentlyContinue).TotalVirtualMemorySize) / 1MB)
if ($commitGb -gt 0 -and $commitGb -lt 56) {
    Write-Warning ("Pouca memória virtual: {0} GB (RAM {1} GB + arquivo de paginação). O jogo precisa de cerca de 56 GB (recomendado 64): aumente o arquivo de paginação para {2} GB em Configurações avançadas do sistema > Desempenho > Avançado > Memória virtual, ou ele pode fechar ao entrar no mundo." -f $commitGb, $ramGb, [math]::Max(64 - $ramGb, 16))
}
# Matport (2026-12-01): frame generation runs on the upscaler's pass (DLSS, or FSR for PC on AMD and
# Intel): each upscaling notes the depth and motion vectors the generated frames are made from. Asked
# for with the upscaling off, it stayed off ("FRAME GEN OFF: FSR 3 NEEDS DLSS UPSCALING ON": an RTX
# 5070 on Series X, an RX 7600 on Series S). The upscaler then draws the scene at the size it had with
# it off: on Series X the picture's own (DLAA, or FSR's native AA); on Series S the game's 720 lines,
# which is Quality there (`play.rs` S_SIZES; DLAA would draw 1080). Nothing of the picture is given
# up, and frame generation runs.
if ($FrameGen -and $Dlss -eq 'off' -and ($gpuVendor -eq 'nvidia' -or "$env:BRAVICE_FSR_PC" -ne '0')) {
    $Dlss = if ($SeriesS) { 'quality' } else { 'dlaa' }
    Write-Host ("Geração de quadros pedida com DLSS/FSR desligado: ela precisa do upscaler, que fica em {0}, na mesma resolução de antes." -f $(if ($SeriesS) { 'Qualidade (720p, como o jogo)' } else { 'DLAA / FSR nativo' }))
}
if ($gpuVendor -ne 'nvidia') {
    # Matport (2026-12-01): on AMD and Intel the title's FidelityFX is served by AMD's FidelityFX for PC
    # (BRAVICE_FSR_PC=1, amd_fidelityfx_upscaler_dx12.dll): FSR 4 where the card and driver offer it
    # (RX 9000, and RX 6000/7000 with recent drivers), FSR 3.1 elsewhere. The quality chosen for DLSS in
    # the launcher is FSR's here (performance: half the size). With it, FSR 3 frame generation runs
    # without DLSS (the title's own upscaler, which stopped the title beside it, is never made).
    # BRAVICE_FSR_PC=0 in the environment keeps the title's own upscaler, as before.
    $fsrQuality = $Dlss
    # Older AMD/Intel menu files saved DLSS=off because this PC path did not exist yet.
    # On these cards, map that legacy value to FSR Quality; use BRAVICE_FSR_PC=0 to opt out.
    if ($fsrQuality -eq 'off' -and "$env:BRAVICE_FSR_PC" -ne '0') {
        $fsrQuality = 'quality'
        Write-Host 'AMD/Intel: configuração antiga "upscaler off" convertida para AMD FSR Quality.'
    }
    $wantFrameGen = $FrameGen
    $Dlss = 'off'; $FrameGen = $false; $FrameGenReady = $false
    $fx = if ($env:BRAVICE_FIDELITYFX_DIR) { $env:BRAVICE_FIDELITYFX_DIR } else { Join-Path $repo 'amd-sdk\FidelityFX\bin' }
    $usePc = "$env:BRAVICE_FSR_PC" -ne '0' -and $fsrQuality -ne 'off'
    $amdFiles = 'amd_fidelityfx_upscaler_dx12.dll', 'amd_fidelityfx_loader_dx12.dll', 'amd_fidelityfx_framegeneration_dx12.dll'
    if ($usePc -and @($amdFiles | Where-Object { -not (Test-Path -LiteralPath (Join-Path $fx $_)) }).Count -gt 0) {
        $fetchAmd = Join-Path $PSScriptRoot 'get-amd-fsr.ps1'
        if (Test-Path -LiteralPath $fetchAmd) {
            Write-Host 'Preparando os arquivos do AMD FSR 4 / 3.1 (repositório oficial da AMD) ...'
            try { & $fetchAmd -To $fx } catch { Write-Warning "Os arquivos do AMD FSR não puderam ser preparados: $($_.Exception.Message)" }
        }
    }
    if ($usePc -and (Test-Path -LiteralPath (Join-Path $fx 'amd_fidelityfx_upscaler_dx12.dll'))) {
        $settings.BRAVICE_FSR_PC = '1'
        $settings.BRAVICE_DLSS_MODE = if ($fsrQuality -eq 'dlaa') { 'dlaa' } else { $fsrQuality }
        $settings.BRAVICE_FIDELITYFX_DIR = $fx
        if ($wantFrameGen) {
            $settings.BRAVICE_FSR_FRAMEGEN = '1'; $settings.BRAVICE_FRAMEGEN_X = '2'
            # Frame generation's buffers take room on the card: a fifth of it is left them.
            $settings.BRAVICE_TEXTURE_ROOM_PERCENT = '80'
        }
        Write-Host ("Placa {0} detectada ({1}): upscale AMD FSR 4/3.1 ({2}){3}." -f $gpuVendor.ToUpperInvariant(), ($gpuNames -join ', '), $fsrQuality, $(if ($wantFrameGen) { ', geração de quadros FSR 2x' } else { '' }))
    } elseif ($fsrQuality -ne 'off' -or $wantFrameGen) {
        Write-Host ("Placa {0} detectada ({1}): sem os arquivos do AMD FSR, o jogo usa o upscaler dele e fica sem geração de quadros." -f $gpuVendor.ToUpperInvariant(), ($gpuNames -join ', '))
    }
    if (-not $SeriesS -and $ramGb -gt 0 -and $ramGb -le 16) {
        Write-Host "Com $ramGb GB de RAM, o perfil Series S foi o mais estável numa placa AMD (Series X 1440p ficou sem memória). Escolha Series S no lançador."
    }
}
$settings.BRAVICE_MENU_GPU = $gpuVendor

if ($Dlss -ne 'off') {
    # Check/fetch NVIDIA's official files on every normal game start. The fetcher is quick when
    # everything is already present; otherwise it downloads only what is missing and verifies
    # Authenticode signatures before the files can be used.
    $sl = if ($env:BRAVICE_STREAMLINE_DIR) { $env:BRAVICE_STREAMLINE_DIR } else { Join-Path $repo 'nvidia-sdk\Streamline\bin\x64' }
    if (-not $env:BRAVICE_STREAMLINE_DIR) {
        $fetchNvidia = Join-Path $PSScriptRoot 'get-nvidia-sdks.ps1'
        if (Test-Path -LiteralPath $fetchNvidia) {
            Write-Host "Checking NVIDIA DLSS files (official NVIDIA Streamline release) ..."
            try { & $fetchNvidia }
            catch { Write-Host "NVIDIA files could not be prepared: $($_.Exception.Message)" }
        } else {
            Write-Host "NVIDIA downloader not found: $fetchNvidia"
        }
    }
    $requiredNvidiaDlls = 'sl.interposer.dll', 'sl.common.dll', 'sl.dlss.dll', 'sl.dlss_g.dll', 'sl.reflex.dll', 'sl.pcl.dll', 'nvngx_dlss.dll', 'nvngx_dlssg.dll'
    $missingNvidiaDlls = @($requiredNvidiaDlls | Where-Object { -not (Test-Path -LiteralPath (Join-Path $sl $_)) })
    if ($missingNvidiaDlls.Count -eq 0) {
        $settings.BRAVICE_DLSS = '1'; $settings.BRAVICE_DLSS_MODE = $Dlss; $settings.BRAVICE_STREAMLINE_DIR = $sl
        if ($FrameGen) { $settings.BRAVICE_FRAMEGEN = '1'; $settings.BRAVICE_FRAMEGEN_X = [string]$timesWanted }
        elseif ($FrameGenReady -and -not $NoFrameGenReady) { $settings.BRAVICE_FRAMEGEN = '1'; $settings.BRAVICE_FRAMEGEN_X = '0' }   # ready, off
        # Frame generation takes 1.5 to 2 GB of the card's memory, which the layer otherwise fills with textures up
        # to nine tenths of its budget (on a 12 GB card it then ran out: no generated frames). On from the start, it
        # is left a fifth of the budget; ready but off, a little less is held back.
        if ($settings.BRAVICE_FRAMEGEN -eq '1') { $settings.BRAVICE_TEXTURE_ROOM_PERCENT = if ($FrameGen) { '80' } else { '86' } }
    } else {
        Write-Host ("NVIDIA DLSS unavailable: missing {0}. The game will start without DLSS/frame generation." -f ($missingNvidiaDlls -join ', '))
        if ($env:BRAVICE_STREAMLINE_DIR) { Write-Host "Check BRAVICE_STREAMLINE_DIR: $sl" }
    }
}
# AMD FSR 3 frame generation: made ready as DLSS Frame Generation is (on, or ready and off for the F1 menu).
# auto: the layer uses it only where DLSS Frame Generation does not run; fsr: DLSS Frame Generation is not asked.
if ($FgType -ne 'dlss' -and ($FrameGen -or ($FrameGenReady -and -not $NoFrameGenReady))) {
    $fx = if ($env:BRAVICE_FIDELITYFX_DIR) { $env:BRAVICE_FIDELITYFX_DIR } else { Join-Path $repo 'amd-sdk\FidelityFX\bin' }
    # Series X and Series S both support the FSR backend when DLSS upscaling is enabled.
    $settings.BRAVICE_FSR_FRAMEGEN = '1'; $settings.BRAVICE_FIDELITYFX_DIR = $fx
    if (-not (Test-Path (Join-Path $fx 'amd_fidelityfx_framegeneration_dx12.dll'))) {
        $gpuName = (Get-CimInstance Win32_VideoController -ErrorAction SilentlyContinue |
            Where-Object { $_.Name -match 'NVIDIA' } | Select-Object -First 1).Name
        # Auto uses FSR on RTX 20/30 (no native DLSS FG). Explicit FSR also supports RTX 40/50.
        $needsFsr = ($FgType -eq 'fsr') -or ($gpuName -match 'RTX\s*2[0-9]\d\d|RTX\s*3[0-9]\d\d')
        if ($needsFsr) {
            $fetchAmd = Join-Path $PSScriptRoot 'get-amd-fsr.ps1'
            if (Test-Path -LiteralPath $fetchAmd) {
                Write-Host 'Preparing AMD FidelityFX FSR 3 files from the official AMD repository ...'
                try { & $fetchAmd -To $fx }
                catch { Write-Warning "AMD FSR files could not be prepared: $($_.Exception.Message)" }
            }
        } else {
            Write-Host 'AMD FSR files are not needed for Auto on this GPU; DLSS Frame Generation is the selected backend.'
        }
    }
    if ($FgType -eq 'fsr') { $settings.Remove('BRAVICE_FRAMEGEN') }
    if (-not $settings.BRAVICE_FRAMEGEN_X) { $settings.BRAVICE_FRAMEGEN_X = if ($FrameGen) { [string]$timesWanted } else { '0' } }
    if (-not $settings.BRAVICE_TEXTURE_ROOM_PERCENT) { $settings.BRAVICE_TEXTURE_ROOM_PERCENT = if ($FrameGen) { '80' } else { '86' } }
}
if ($fpsWanted -gt 0) { $settings.BRAVICE_FRAME_INTERVAL_US = [string][int][math]::Round(1000000 / $fpsWanted) }
foreach ($k in $menu.Keys) {
    if ($k -like 'BRAVICE_MENU_*') { continue }
    if ($menu[$k]) { $settings[$k] = $menu[$k] } else { $settings.Remove($k) }
}
# A legacy F1 file may contain BRAVICE_FSR_PC=0/1 from a previous run. The explicit
# environment opt-out wins; otherwise AMD/Intel must keep the PC upscaler enabled.
if ($gpuVendor -ne 'nvidia') {
    if ("$env:BRAVICE_FSR_PC" -eq '0') {
        $settings.Remove('BRAVICE_FSR_PC')
        $settings.Remove('BRAVICE_FSR_FRAMEGEN')
    } elseif ($usePc -and (Test-Path -LiteralPath (Join-Path $fx 'amd_fidelityfx_upscaler_dx12.dll'))) {
        # (Only with AMD's upscaler there, as above: without it the PC path cannot run.)
        $settings.BRAVICE_FSR_PC = '1'
        $settings.BRAVICE_DLSS_MODE = if ($fsrQuality -eq 'dlaa') { 'dlaa' } else { $fsrQuality }
        $settings.BRAVICE_FIDELITYFX_DIR = $fx
    }
}
foreach ($k in $More.Keys) { $settings[$k] = $More[$k] }
if ($Cheats) { $settings.BRAVICE_CHEATS = '1' }
$console = if ($SeriesS) { 'series-s' } else { 'series-x' }
# For the menu: what it shows as the current choices, where it saves, and how it starts the game again
# (-More is not carried over a restart from the menu).
$settings.BRAVICE_MENU_CONSOLE = $console
$settings.BRAVICE_MENU_RES = $outputResolution
# (On AMD and Intel the row is FSR for PC's quality: recorded as 'off' before, the F1 menu showed the
# upscaling off and a restart from it came back without FSR, and so without frame generation.)
$settings.BRAVICE_MENU_DLSS = if ($settings.BRAVICE_DLSS -eq '1') { $Dlss } elseif ($settings.BRAVICE_FSR_PC -eq '1') { $fsrQuality } else { 'off' }
$settings.BRAVICE_MENU_S_RES = if ($SeriesS) {
    switch ($settings.BRAVICE_MENU_DLSS) {
        'dlaa' { '1080' }
        'quality' { '720' }
        'balanced' { '626' }
        'performance' { '540' }
        default { '720' }
    }
} else { '720' }
$settings.BRAVICE_MENU_FRAMEGEN = if ($settings.BRAVICE_FRAMEGEN -eq '1' -or $settings.BRAVICE_FSR_FRAMEGEN -eq '1') { [string]$settings.BRAVICE_FRAMEGEN_X } else { '0' }
$settings.BRAVICE_MENU_FG_TYPE = $FgType
$settings.BRAVICE_MENU_FPS = [string]$fpsWanted
$settings.BRAVICE_MENU_FILE = $menuFile
$settings.BRAVICE_MENU_PLAY = $MyInvocation.MyCommand.Path
$settings.BRAVICE_MENU_ARGS = "-Exe '$($Exe -replace "'", "''")' -Build $Build$(if ($FrameGenReady -and -not $NoFrameGenReady) { ' -FrameGenReady' })"

if (-not (Test-Path -LiteralPath $Exe)) { Write-Host "No $Exe."; return }
# Switches left over in this window are cleared; path settings stay (bravice.toml gives them otherwise).
$paths = 'BRAVICE_CONFIG', 'BRAVICE_GAME_DIR', 'BRAVICE_CACHE_DIR', 'BRAVICE_DATA_DIR', 'BRAVICE_STREAMLINE_DIR', 'BRAVICE_FIDELITYFX_DIR'
Get-ChildItem Env:BRAVICE_* -ErrorAction SilentlyContinue | Where-Object { $_.Name -notin $paths } | ForEach-Object { Remove-Item "Env:$($_.Name)" }
foreach ($k in $settings.Keys) { Set-Item "Env:$k" $settings[$k] }
if ($Warm) {
    $env:BRAVICE_HOST_WAVE = '32'
    Write-Host 'Making ahead the pipelines earlier runs drew with, with this start''s switches. Do not play meanwhile.'
    Push-Location $repo
    try { & $bravice warm --used } finally { Pop-Location }
    return
}

# Matport: one click on JOGAR is enough. The shaders are prepared before the game opens the first
# time for this layer build, this game, this graphics driver and these switches (the translations
# depend on them), and never again while those stay the same: a marker in the cache says so.
# -NoAutoPreload or BRAVICE_AUTO_PRELOAD=0 turns that off.
$preloadMarker = Join-Path $env:BRAVICE_CACHE_DIR 'matport-preload-ok.txt'
$preloadKey = ''
try {
    $driver = (Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}\0*' -ErrorAction SilentlyContinue |
        Where-Object { $_.DriverDesc } | ForEach-Object { "$($_.DriverDesc) $($_.DriverVersion)" }) -join '; '
    $layer = Get-Item -LiteralPath $bravice
    $game = Get-Item -LiteralPath $Exe
    $switchText = ($settings.GetEnumerator() | Where-Object { $_.Name -notmatch '^BRAVICE_(MENU_|CHEATS|FRAME_INTERVAL|MNK|FPS_LINE|DLSS|FRAMEGEN|FSR_|STREAMLINE|FIDELITYFX|TEXTURE_ROOM|LEVELS_ON_DEMAND|HEAP_RECHECK|SUBMIT_FRAMES|HELPER_PRIORITY|PIPELINE_WAIT|LAND_SKIP|TITLE_AFFINITY|WIDE_SPIN|THIN_THREADS|TEXTURE_LOOK|FILE_CACHE|LIST_UPLOAD_POOL|WARM_SPARE|TITLE_ASSERTS|SSD_CACHE)' } | Sort-Object Name | ForEach-Object { "$($_.Name)=$($_.Value)" }) -join ' '
    $preloadKey = "layer $($layer.Length) $($layer.LastWriteTimeUtc.Ticks) | game $($game.FullName) $($game.Length) | driver $driver | console $console | $switchText"
} catch { }
# A key that could not be made left the preparation out without a word (the game opened at once,
# stuttering, textures missing): without one it is made every start, as no marker can match it.
if (-not $preloadKey) { $preloadKey = "unknown $((Get-Date).Ticks)" }
$background = $false
# Matport: where the background preparation writes "made total" (the game's count and the launcher's bar read it).
$progressFile = Join-Path $env:LOCALAPPDATA 'bravice\prep-progress.txt'
Remove-Item -LiteralPath $progressFile -ErrorAction SilentlyContinue
$autoPreload = -not $NoAutoPreload -and $env:BRAVICE_AUTO_PRELOAD -ne '0' -and $preloadKey
$prepWhy = if ($preload) { 'asked for (-Preload)' } elseif (-not $autoPreload) { 'off (-NoAutoPreload or BRAVICE_AUTO_PRELOAD=0)' } else { '' }
if ($autoPreload -and -not $preload) {
    $done = if (Test-Path -LiteralPath $preloadMarker) { (Get-Content -LiteralPath $preloadMarker -Raw).Trim() } else { '' }
    # The pipelines the game made in a session are noted in the cache (known-*.bin) and made ahead by the
    # next preparation, before the game opens. With the marker standing, those noted after the last
    # preparation were left to be made while playing, session after session (stutter, things drawn late):
    # newer notes than the marker are prepared too, which takes seconds when little is new.
    $learned = $false
    if ($done -eq $preloadKey) {
        $markedAt = (Get-Item -LiteralPath $preloadMarker).LastWriteTimeUtc
        $learned = @('known-pipelines.bin', 'known-shaders.bin' | ForEach-Object { Join-Path $env:BRAVICE_CACHE_DIR "pipelines\$_" } |
            Where-Object { (Test-Path -LiteralPath $_) -and (Get-Item -LiteralPath $_).LastWriteTimeUtc -gt $markedAt }).Count -gt 0
    }
    $prepWhy = if (-not $done) { 'first preparation' } elseif ($done -ne $preloadKey) { 'new runtime, game, driver or switches' } elseif ($learned) { 'pipelines learned since the last preparation' } else { 'up to date' }
    if ($done -ne $preloadKey -or $learned) {
        # Prepared before the game opens (the launcher shows the steps on its bar), not beside it: beside
        # it the game opened with the shaders still being made and the launcher said "Shaders:
        # PREPARANDO" while it was played (2026-12-01). BRAVICE_PREP_BESIDE_GAME=1: beside it, as before.
        if ($prepBesideGame) {
            $background = $true
            Write-Host 'Primeira vez com esta versão, este driver ou estas opções: os shaders são preparados em segundo plano enquanto o jogo abre (a contagem aparece no canto inferior esquerdo).'
        } else {
            $preload = $true
            Write-Host $(if ($learned) { 'O jogo aprendeu pipelines novos na última sessão: eles são preparados antes de o jogo abrir.' } else { 'Primeira vez com esta versão, este driver ou estas opções: os shaders são preparados antes de o jogo abrir.' })
        }
    } else {
        Write-Host 'Shaders já preparados para esta versão: abrindo o jogo.'
    }
}

$logs = Join-Path $env:LOCALAPPDATA 'bravice\logs'; New-Item -ItemType Directory -Force $logs | Out-Null
$log = Join-Path $logs ('bravice-nvidia-{0:yyyyMMdd-HHmmss}.log' -f (Get-Date))
$writer = [IO.StreamWriter]::new($log, $false, [Text.UTF8Encoding]::new($false)); $writer.AutoFlush = $true
$writer.WriteLine("# console=$console build=$Build preload=$preload switches: " + (($settings.GetEnumerator() | Sort-Object Name | ForEach-Object { "$($_.Name)=$($_.Value)" }) -join ' '))
$writer.WriteLine("# shader preparation: $(if ($preload) { 'before the game' } elseif ($background) { 'beside the game' } else { 'none' }) ($prepWhy)")
Write-Host "Log: $log"
Push-Location $repo   # bravice.toml is read from here
try {
    if ($preload) {
        # With this start's switches (the translations depend on them); its lines go to the log too.
        Write-Host 'Preloading shaders before the game starts. This takes a while (see the lines below).'
        $began = Get-Date
        # (Split-Path -LiteralPath with -Parent: no such parameter set in Windows PowerShell 5.1.)
        & $bravice preload ([IO.Path]::GetDirectoryName($Exe)) 2>&1 | ForEach-Object { $line = "$_"; $writer.WriteLine("# preload: $line"); $line }
        $how = if ($LASTEXITCODE -eq 0) { 'done' } else { "ended with code $LASTEXITCODE" }
        if ($LASTEXITCODE -eq 0 -and $preloadKey) {
            try { New-Item -ItemType Directory -Force (Split-Path $preloadMarker) | Out-Null; Set-Content -LiteralPath $preloadMarker -Value $preloadKey -Encoding UTF8 } catch { }
        }
        $said = 'Preload {0} after {1:N1} min. Starting the game.' -f $how, ((Get-Date) - $began).TotalMinutes
        $writer.WriteLine("# $said"); Write-Host $said
    }
}
finally { Pop-Location }
# Matport: the first time, the preparation runs beside the game instead of before it, at idle
# priority and on few threads (the game comes first); warm-done.txt keeps what it made, so if the
# game closes before it ends, the next start goes on from there.
$prep = $null
if ($background) {
    $env:BRAVICE_PROGRESS_FILE = $progressFile
    Set-Content -LiteralPath $progressFile -Value '0 0' -Encoding ASCII -ErrorAction SilentlyContinue
    $prepLog = Join-Path $logs ('preparo-{0:yyyyMMdd-HHmmss}.log' -f (Get-Date))
    # Beside the game the library step is left to the game (it made the same pipelines the game
    # was making, at 6-10 fps); only the child process sees this.
    $env:BRAVICE_PREP_BESIDE = '1'
    try {
        $prep = Start-Process -FilePath $bravice -ArgumentList @('preload', "`"$([IO.Path]::GetDirectoryName($Exe))`"", '--jobs', '2') `
            -WorkingDirectory $repo -WindowStyle Hidden -PassThru -RedirectStandardOutput $prepLog -RedirectStandardError "$prepLog.err"
        Remove-Item Env:BRAVICE_PREP_BESIDE -ErrorAction SilentlyContinue
        $null = $prep.Handle   # (so ExitCode can be read after it ends)
        try { $prep.PriorityClass = 'Idle' } catch { }
        $writer.WriteLine("# preparing in the background (process $($prep.Id)), log $prepLog")
    } catch {
        Write-Host "Não foi possível preparar em segundo plano: $($_.Exception.Message)"
        $prep = $null
    }
}
Push-Location $repo
# test_Matport: every line still goes to the log file, but the window shows only what is not
# INFO (warnings, errors, the start's notices): at 3-10 frames a second the game writes some 40
# INFO lines of 300-900 characters a frame, and scrolling them through the terminal and
# ForEach-Object's script block cost the 6-core CPU time the game needs. A filter is also
# much cheaper per line than ForEach-Object in Windows PowerShell 5.1.
filter Write-GameLine {
    $line = "$_"
    $writer.WriteLine($line)
    # (The title ending itself: the player closed it. A crash ends without this line.)
    if ($line.Contains('ending the title')) { $script:titleEnded = $true }
    # (the level comes coloured: " INFO" then an escape code, or plain " INFO ")
    if ($line -cnotmatch ' INFO(\x1b|\s)') { $line }
}
$gameCode = 0
$titleEnded = $false
try {
    & $bravice run $Exe --console $console --execute 2>&1 | Write-GameLine
    $gameCode = $LASTEXITCODE
    # (The launcher tells the player when the game ended with an error code and not by itself.)
    "# game exited with code $gameCode$(if ($titleEnded) { ' (the title ended)' })" | Write-GameLine
}
finally {
    Pop-Location
    if ($prep) {
        if ($prep.HasExited) {
            if ($prep.ExitCode -eq 0 -and $preloadKey) {
                try { Set-Content -LiteralPath $preloadMarker -Value $preloadKey -Encoding UTF8 } catch { }
                $writer.WriteLine('# background preparation done')
            } else { $writer.WriteLine("# background preparation ended with code $($prep.ExitCode)") }
        } else {
            # The game closed first: stop it (and the processes it made); the next start goes on.
            & taskkill.exe /T /F /PID $prep.Id 2>&1 | Out-Null
            $writer.WriteLine('# background preparation stopped with the game; it goes on at the next start')
        }
        Remove-Item -LiteralPath $progressFile -ErrorAction SilentlyContinue
    }
    $writer.Dispose()
}
exit $gameCode
