# Starts your own copy of the title on foxhound with the settings tested on an RTX 4070 SUPER (Series X profile,
# 2560x1440 output, DLSS Quality when NVIDIA Streamline is set up).
#
#   .\scripts\play-foxhound.ps1 -Exe 'D:\MyDump\game_scarlett_master.exe'
#   .\scripts\play-foxhound.ps1 -Exe ... -Dlss off            the title's own upscaling, no DLSS
#   .\scripts\play-foxhound.ps1 -Exe ... -Dlss balanced -FrameGen
#   .\scripts\play-foxhound.ps1 -Exe ... -SeriesS             Series S profile (1280x720 inside, faster, softer)
#   .\scripts\play-foxhound.ps1 -Exe ... -Build diag          diagnostics build (slower; captures, timelines)
#   .\scripts\play-foxhound.ps1 -Exe ... -More @{VICTORY_AMBIENT_SPECULAR='0'}   add or override switches
#
# In the game, F1 opens a settings menu (arrow keys pick and change, Enter does it). What it saves goes to
# victory-settings.txt in the repository's folder is applied at every start; an explicit -FgType
# takes precedence over the saved F1 choice. Delete that file to return to the script defaults.
#
# The first start downloads the prebuilt layer (or builds from source if needed), then prepares NVIDIA's DLSS files if DLSS is enabled. Run from a normal window, not as administrator. Each run writes a log to
# %LOCALAPPDATA%\victory\logs. Every VICTORY_... switch is described in a comment where the code reads it.
param(
    # The game's executable; left out: the path in game-path.txt beside the scripts folder.
    [string]$Exe,
    [ValidateSet('diag', 'release')][string]$Build = 'release',
    [switch]$SeriesS,
    # Explicit Series X selection lets launchers override an older F1 Series S setting.
    [switch]$SeriesX,
    # 1440: output and scene 2560x1440 (Series X, the image is patched); 1080to1440: scene 1920x1080 upscaled by
    # the title; 4k: the stock Series X output (3840x2160).
    [ValidateSet('1440', '1080to1440', '4k')][string]$Res = '1440',
    # DLSS Super Resolution in place of the title's upscaling; needs NVIDIA Streamline (README).
    [ValidateSet('off', 'dlaa', 'quality', 'balanced', 'performance')][string]$Dlss = 'quality',
    # DLSS Frame Generation (RTX 40 or later, hardware-accelerated GPU scheduling on); needs DLSS.
    [switch]$FrameGen,
    # Explicitly keep frame generation off, overriding an older F1 setting.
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
    # even on an RTX 40/50; 2X only). FSR 3 needs AMD's FidelityFX DLLs (VICTORY_FIDELITYFX_DIR, else
    # amd-sdk\FidelityFX\bin here, where Get-AMD-FSR.cmd puts them) and, on Series X, DLSS for the upscaling (the title's own takes Series S sizes).
    [ValidateSet('auto', 'dlss', 'fsr')][string]$FgType = 'auto',
    # Frames begin every 1/Fps s whatever the title asks (it asks 1/30). 1000, the default: no cap, a frame
    # begins as soon as the last is done. 30: the title's own rate.
    [ValidateRange(1, 1000)][int]$Fps = 1000,
    # Every shader and the loading pipelines made first (`victory preload`), then the game; the F1 menu's
    # PRELOAD SHADERS starts this again with it.
    [switch]$Preload,
    # Matport launcher's SHADERS button: the pipelines earlier runs drew with are made ahead, with this
    # start's switches set (the translations depend on them), then nothing else is started.
    [switch]$Warm,
    [hashtable]$More = @{}
)
$fgTypeWasSpecified = $PSBoundParameters.ContainsKey('FgType')
# Explicit launcher choices take precedence over the F1 settings file.
$dlssWasSpecified = $PSBoundParameters.ContainsKey('Dlss')
$seriesProfileWasSpecified = $PSBoundParameters.ContainsKey('SeriesS') -or $PSBoundParameters.ContainsKey('SeriesX')
$frameGenWasSpecified = $PSBoundParameters.ContainsKey('FrameGen') -or $PSBoundParameters.ContainsKey('NoFrameGen')
$frameGenXWasSpecified = $PSBoundParameters.ContainsKey('FrameGenX')
if ($NoFrameGen) { $FrameGen = $false }
if ($SeriesX) { $SeriesS = $false }
$repo = Split-Path $PSScriptRoot -Parent
# Portable: nothing of one PC is written in the files. The game's path comes from -Exe or game-path.txt
# (one line, made by the launcher), the game folder from it, the cache under %LOCALAPPDATA%.
$gamePathFile = Join-Path $repo 'game-path.txt'
if (-not $Exe -and (Test-Path -LiteralPath $gamePathFile)) {
    $Exe = (Get-Content -LiteralPath $gamePathFile | Where-Object { $_.Trim() } | Select-Object -First 1).Trim().Trim('"')
}
if (-not $Exe) { Write-Host "Where is the game? Give -Exe '...\game_scarlett_master.exe', or put that path in $gamePathFile."; return }
if (-not $env:VICTORY_GAME_DIR) { $env:VICTORY_GAME_DIR = [IO.Path]::GetDirectoryName($Exe) }
if (-not $env:VICTORY_CACHE_DIR) { $env:VICTORY_CACHE_DIR = Join-Path $env:LOCALAPPDATA 'victory\cache-nv9' }# The F1 menu's "PRELOAD SHADERS" restarts this with -Preload (and VICTORY_PRELOAD=1, read here before the
# switches below are cleared).
$preload = $Preload -or $env:VICTORY_PRELOAD -eq '1'
# What the F1 menu saved: its own choices (VICTORY_MENU_...) stand in for this script's options, and its
# switches go over the settings below. An empty value unsets a switch.
$menuFile = Join-Path $repo 'victory-settings.txt'
$menu = [ordered]@{}
if (Test-Path -LiteralPath $menuFile) {
    foreach ($line in Get-Content -LiteralPath $menuFile) {
        if ($line -match '^\s*(VICTORY_[A-Z0-9_]+)\s*=(.*)$') { $menu[$Matches[1]] = $Matches[2].Trim() }
    }
}
$fpsWanted = $Fps
if (-not $seriesProfileWasSpecified -and $menu.Contains('VICTORY_MENU_CONSOLE')) { $SeriesS = $menu['VICTORY_MENU_CONSOLE'] -eq 'series-s' }
if ($menu['VICTORY_MENU_RES'] -in '1440', '1080to1440', '4k') { $Res = $menu['VICTORY_MENU_RES'] }
if (-not $dlssWasSpecified -and $menu['VICTORY_MENU_DLSS'] -in 'off', 'dlaa', 'quality', 'balanced', 'performance') { $Dlss = $menu['VICTORY_MENU_DLSS'] }
$timesWanted = $FrameGenX
if (-not $frameGenWasSpecified -and $menu.Contains('VICTORY_MENU_FRAMEGEN')) {
    # 0: off; 2 to 6: that many frames shown for each one rendered (1, from an older file: 2).
    $FrameGen = $menu['VICTORY_MENU_FRAMEGEN'] -match '^[1-6]
if (-not $fgTypeWasSpecified -and $menu['VICTORY_MENU_FG_TYPE'] -in 'auto', 'dlss', 'fsr') { $FgType = $menu['VICTORY_MENU_FG_TYPE'] }
if ($menu['VICTORY_MENU_FPS'] -match '^\d+$' -and [int]$menu['VICTORY_MENU_FPS'] -ge 1 -and [int]$menu['VICTORY_MENU_FPS'] -le 1000) { $fpsWanted = [int]$menu['VICTORY_MENU_FPS'] }
$settings = @{
    # Submission and copy machinery
    VICTORY_THIN = '1'; VICTORY_JOIN_PARTS = '8'; VICTORY_RELAY = '2'; VICTORY_RELAY_COPY = '1'; VICTORY_WIDE_BACK = '1'
    # test_Matport A/B (2026-11-28): card steps at stage 1 saved the 7 ms of planning but brought back
    # 26 ms a frame of waiting for flights (submitting thread 66 -> 83 ms, 15:27 run): stays at 2.
    VICTORY_CARD_REHASH_RUNS = '1'; VICTORY_JOIN_COPIES = '1'; VICTORY_CARD_STEPS = '2'; VICTORY_CARD_AWAKE = '1'
    VICTORY_CARD_BUFFERS_MIN_KB = '64'; VICTORY_INDIRECT_WINDOW = '1'; VICTORY_INDIRECT_BATCH = '2'
    VICTORY_UPLOAD_AHEAD = '1'; VICTORY_SHOW_AFTER = '1'; VICTORY_MAP_THREADS = '1'
    # Shader writes into big write-combined copies stay on the card (-5 ms a frame)
    VICTORY_WC_NO_BACK = '1'; VICTORY_WC_NO_BACK_MIN_KB = '1024'
    # The title's page-mapping copies kept without Windows views (no cutscene freezes at scene cuts)
    VICTORY_SOFT_VIEWS = 'copies'
    # Textures: pool with no blocks made ahead, 16 ms a pass, no catch-up, levels not on demand (sharp)
    VICTORY_TEXTURE_POOL = '1'; VICTORY_RIPE_BLOCKS = '0'; VICTORY_TEXTURE_NO_WAIT = '1'; VICTORY_TEXTURE_CATCHUP = '0'
    VICTORY_TEXTURE_STAGE_MS = '16'; VICTORY_LEVELS_ON_DEMAND = '0'
    VICTORY_PRELUDE_UPLOADS = '1'; VICTORY_SHOW_NEW_LATER = '1'; VICTORY_POOL_SMALL = '0'; VICTORY_TABLED_REREAD = '1'
    VICTORY_QUEUE_HOST_TEXTURES = '0'
    # Descriptor heaps' records
    VICTORY_HEAP_SYNC_FIRST = '1'; VICTORY_SYNC_IN_PLACE = '1'; VICTORY_SPANS_QUICK = '1'; VICTORY_SYNC_FINE = '1'
    VICTORY_HEAP_SYNC_AT_SUBMIT = '1'
    # Light without the title's ray tracing: an estimate of indirect light and of reflections
    # test_Matport (2026-11-28 13:11 run): faces went black in dim rooms, where little light comes
    # back from the surfaces the estimate starts from: 1.0 in place of 0.8, and the creases'
    # shade (eye sockets, the face's folds) at 0.6 of its strength in place of 1.0.
    VICTORY_AMBIENT = '1.0'; VICTORY_AMBIENT_AIR = '1.5'; VICTORY_AMBIENT_SPECULAR = '1'
    VICTORY_AMBIENT_SHADE = '0.6'
    # The title's two water light programs left out (5dc3b25986622949, 6f225b641c5b0708): from
    # the boat on they drew the dark square tiles on the sea of the 13:11 run, and cost about 15 ms
    # of the card a frame (README). The water is then a little darker and bluer.
    VICTORY_WATER_LIGHT = '0'
    # Pixel programs keep the console's early depth test
    VICTORY_EARLY_DEPTH = '1'
    # Left out: the decal heap's defragmentation (5.6 ms of GPU a frame) and the heat-haze pass (smeared blocks)
    VICTORY_LEAVE_OUT = '02384a60fda6f2d0,731a39171b568298'
    # Pipelines the title makes are written down, so `victory warm` can make them ahead
    VICTORY_PIPELINE_BOOK = '1'
    # Memory stack (skornuta): unused texture slots given back, old allocators taken anew, small buffers packed
    VICTORY_SLOT_EVICT = '1'
    VICTORY_ALLOCATOR_TRIM = '1'
    VICTORY_BUDGET_PACK = '1'
    # --- test_Matport: a 6-core CPU (Ryzen 5 3600, 12 threads), log of 2026-11-27 22:54 ---
    # New memory resident as it is made: 735,000 MakeResident calls took 434 s of a 24-minute run.
    VICTORY_WAIT_RESIDENT = 'mapped'
    # The refreshes of a submission (about 8,000 a frame, 20-24 ms of the submitting thread, the
    # frame's critical path) run on the wide threads, 4 here by default; the timeline of 14:57 had
    # the list threads idle about a third of the frame meanwhile, waiting for that thread. 6.
    VICTORY_WIDE_THREADS = '6'
    # Renderer port #1 (port.rs): the title's 174 MB graphics heap (its ring of constants, what the
    # skinning passes write) used in place, read and written by the card where the title has it, in
    # place of a host copy refreshed, compared and fetched back every frame (17 MB a frame in ~600
    # pieces, port.rs). The city's 54 MB a frame of refreshes (16:18 run) are the frame's cost.
    # OFF after the 17:25 city run: no copies of the heap, steadier picture, but ~18,000 constant
    # fills a frame read out of it on the CPU waited for flights: 134 ms a frame, 6 fps. Needs the
    # port's constant-buffer part (VIctory-NV-belobug's VICTORY_PORT_CBV) first.
    # Measured (17:40 run): of ~13,000 such fills a frame only 4 % start on 256 bytes (the rest on
    # 16, the console's rule), so constant buffer views in place would spare few of them.
    # On again with the two switches below: the port's waits (17:25 run, 'title memory read'
    # 107 ms a frame) came from submissions refused because a fill read what a title copy at its
    # place in a list writes (0.93 a frame), each waiting for every flight to land.
    # OFF after the 18:08 run: the heap in place lives in system memory (no Resizable BAR, PCIe 3.0 x8),
    # so shaders read constants over the bus: card 97% busy, 91 ms a frame on the GPU (14 without), 5.6 fps vs 10.
    # VICTORY_PORT_CONSTANTS = '1'
    # Such fills done on the card out of the bytes the copy reads, not the submission refused
    # (card_steps.rs: 9-14 ms a frame of waiting in the boat cutscene on an RTX 4070 SUPER).
    VICTORY_PLACED_READS = '1'
    # A copy at its place only in the way of what stands behind it in the lists (card_steps.rs:
    # refused submissions stood 40-60 ms until the flights landed, run n19).
    VICTORY_PLACED_ORDER = '1'
    # The title's write faults open a guarded block without waiting for the guards' lock (watch.rs
    # `unlocked`): in the city its threads waited 61-71 ms a frame for it, all threads ~140 ms
    # (diag run 18:47 of 2026-11-28, 397 faults a frame).
    # OFF after the 19:03 run: 8.9 fps, 116 ms/frame against 9.6 and 107 (18:15), same route.
    # VICTORY_FAULT_UNLOCKED = '1'
    # Blocks the title writes again and again stay open 50 ms and are copied at each refresh,
    # without a fault or a change of protection (watch.rs `hot`): 487 blocks made read-only and
    # ~400 faults a frame in that run.
    # OFF after the 18:57 run: 65 MB copied a frame against 52, 8.6 fps against 9.6 (18:15).
    # VICTORY_GUARD_HOT = '50'
    # Fills that read the port's memory done on the card from it (host/card_steps.rs `fill_holder`):
    # the one refusal left in the 17:50 run, 'no host copy holds all of it', 0.9 a frame, each
    # waiting 81-137 ms for every flight to land.
    # VICTORY_PORT_FILLS = '1'
    # OFF after the 15:38 run: threads taking queued parts between their refreshes (shadow.rs
    # `wide_help`) changed nothing measurable: 0.63 ms of refresh per MB copied against 0.60.
    # VICTORY_WIDE_HELP = '1'
    # The driver's background recompiling took about 2.5 cores all the time (VIctory-NV-belobug).
    VICTORY_D3D12_BACKGROUND = '0'
    # Threads of ours: 8 translating + 8 pipeline workers + 4 wide + 3 landing on 12 hardware
    # threads, beside the title's own. Fewer, so the submitting thread and the title get cores.
    VICTORY_PIPELINE_WORKERS = '4'
    VICTORY_THIN_THREADS = '6'
    # Wave64 compute programs NVIDIA's 32-lane waves refuse run with two console lanes per card
    # lane (ported from VIctory-NV-belobug): 6b82bc7d22016cb5 and a10179ab7eda0dc3 were dropped
    # in every run of 2026-11-28 (926c46bab3b86bd6, the underwater picture, 2026.11.28.01 fixes
    # its own way; this is tried after that).
    VICTORY_WAVE64_PAIRED = '1'
    # Colours pixel programs write that are NaN or infinite are written as 0: one such pixel,
    # spread by blur, the temporal passes and DLSS, flickers black on skin and clothes and rings
    # objects in the water (2026-11-28 12:04 run). The black-blob scrub of the older NVIDIA fork,
    # which did not come over to the foxhound base, in the translator.
    VICTORY_COLOR_FINITE = '1'
    # A slot the title writes with another texture of the same dimension goes on showing the
    # old one until the new one is up (default 1: only the same texture moved or resized). In the
    # 12:04 run 2,875 such slots read zeros (black) meanwhile, frames at a time, as characters
    # moved. (251,255 changed dimension: those cannot show the old view and still read zeros.)
    VICTORY_KEEP_SHOWN = '2'
}
if (-not $SeriesS) {
    if ($Res -eq '1440') { $settings.VICTORY_NATIVE_1440P = '1' }
    elseif ($Res -eq '1080to1440') { $settings.VICTORY_RENDER_1080P = '1' }
} else {
    # test_Matport: the room the texture queue keeps for render targets not made yet is sized for
    # Series X at 1440p (3,072 MB, given up once the targets hold half of it). On Series S the
    # targets level off at about 1.2 GB, never half: in the 13:23 run 1.9-2.9 GB stayed kept for
    # targets that never came and the queue said "no room, new textures wait" from the opening
    # cutscene to the end (faces and scenery late). 1,536 MB, given up 8 s after they settle.
    $settings.VICTORY_CARD_ROOM_FOR_TARGETS_MB = '1536'
    $settings.VICTORY_CARD_ROOM_FOR_TARGETS_SETTLE_MS = '8000'
    # 13:38 run (50 min, Series S): the card stood full (6.2 of 6.36 GB the system gave it) and the
    # texture queue said "no room" for most of the run, a few tens of MB short; card copies of title
    # buffers held about 966 MB of their 1,283 MB ceiling while the card was half idle. Capped at
    # 768 MB, so that textures (items that showed black or not at all) get the rest; buffers past it
    # are read from the PC's memory.
    # OFF after the 14:31-15:11 runs: with card copies of title buffers capped, the ones shaders
    # write stayed in the PC's memory and were snapshotted at every submission: 'submit: snapshots'
    # went from 0.0 to 17-18 ms a frame on the submitting thread, the frame's critical path.
    # $settings.VICTORY_CARD_BUFFERS_MB = '768'
    # Back on with VICTORY_CARD_ALL=1 (test 2026-11-28 16:0x): a copy past the cap gets its card
    # side in the PC's memory (shadow.rs `card_for`): it keeps two sides, so shaders' writes are
    # compared on the card and nothing is snapshotted, while the card's own memory goes to textures.
    # OFF after the 17:16 city run: waiting for flights 11 -> 31 ms, the submitting thread 101 -> 133
    # ms a frame, textures still short of room 60 % of the time, and white specks on floors.
    # $settings.VICTORY_CARD_BUFFERS_MB = '768'
    # $settings.VICTORY_CARD_ALL = '1'
    # 14:31 run, opening cutscene: 13,000-27,000 textures queued, up to 14,000 of them due, the
    # oldest waiting 90-200 frames (10-20 s) with room on the card: the pass stops at 16 ms a frame.
    # Catch-up on: while 1,024 or more are due the pass gets three times the time and bytes (48 ms),
    # so a scene's first textures drain in fewer frames; in play, with few due, nothing changes.
    $settings.VICTORY_TEXTURE_CATCHUP = '1'
}
# Normal players get the already-built Windows executable from this project's
# rolling GitHub release. Rust/MSVC are only needed for a source or diagnostics build.
$victory = Join-Path $repo "target\$Build\victory.exe"
if (-not (Test-Path $victory)) {
    if ($Build -eq 'release') {
        try {
            & (Join-Path $PSScriptRoot 'get-victory-binary.ps1') -Destination $victory
        } catch {
            Write-Warning "Could not download the prebuilt runtime: $($_.Exception.Message)"
        }
    }
    if (-not (Test-Path $victory)) {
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
            if ($Build -eq 'diag') { cargo build --locked --profile diag -p victory --features diagnostics }
            else { cargo build --release --locked -p victory }
        } finally { Pop-Location }
        if (-not (Test-Path $victory)) { Write-Host "The build did not make $victory."; return }
    }
}

if ($Dlss -ne 'off') {
    # Check/fetch NVIDIA's official files on every normal game start. The fetcher is quick when
    # everything is already present; otherwise it downloads only what is missing and verifies
    # Authenticode signatures before the files can be used.
    $sl = if ($env:VICTORY_STREAMLINE_DIR) { $env:VICTORY_STREAMLINE_DIR } else { Join-Path $repo 'nvidia-sdk\Streamline\bin\x64' }
    if (-not $env:VICTORY_STREAMLINE_DIR) {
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
        $settings.VICTORY_DLSS = '1'; $settings.VICTORY_DLSS_MODE = $Dlss; $settings.VICTORY_STREAMLINE_DIR = $sl
        if ($FrameGen) { $settings.VICTORY_FRAMEGEN = '1'; $settings.VICTORY_FRAMEGEN_X = [string]$timesWanted }
        elseif ($FrameGenReady -and -not $NoFrameGenReady) { $settings.VICTORY_FRAMEGEN = '1'; $settings.VICTORY_FRAMEGEN_X = '0' }   # ready, off
        # Frame generation takes 1.5 to 2 GB of the card's memory, which the layer otherwise fills with textures up
        # to nine tenths of its budget (on a 12 GB card it then ran out: no generated frames). On from the start, it
        # is left a fifth of the budget; ready but off, a little less is held back.
        if ($settings.VICTORY_FRAMEGEN -eq '1') { $settings.VICTORY_TEXTURE_ROOM_PERCENT = if ($FrameGen) { '80' } else { '86' } }
    } else {
        Write-Host ("NVIDIA DLSS unavailable: missing {0}. The game will start without DLSS/frame generation." -f ($missingNvidiaDlls -join ', '))
        if ($env:VICTORY_STREAMLINE_DIR) { Write-Host "Check VICTORY_STREAMLINE_DIR: $sl" }
    }
}
# AMD FSR 3 frame generation: made ready as DLSS Frame Generation is (on, or ready and off for the F1 menu).
# auto: the layer uses it only where DLSS Frame Generation does not run; fsr: DLSS Frame Generation is not asked.
if ($FgType -ne 'dlss' -and ($FrameGen -or ($FrameGenReady -and -not $NoFrameGenReady))) {
    $fx = if ($env:VICTORY_FIDELITYFX_DIR) { $env:VICTORY_FIDELITYFX_DIR } else { Join-Path $repo 'amd-sdk\FidelityFX\bin' }
    # Asked whatever is here: the layer checks the files and the card, and the start's notice (on the picture for
    # its first 30 s, and in this window) says what runs and why not. On Series X without DLSS it stays off: the
    # title's own upscaling, which it needs, takes the Series S sizes only.
    $settings.VICTORY_FSR_FRAMEGEN = '1'; $settings.VICTORY_FIDELITYFX_DIR = $fx
    if (-not (Test-Path (Join-Path $fx 'amd_fidelityfx_framegeneration_dx12.dll'))) {
        # Download AMD's official FidelityFX files automatically only when FSR is explicitly selected,
        # or when this GPU cannot use NVIDIA DLSS Frame Generation. RTX 40/50 users do not fetch
        # an unused 30 MB package on every fresh installation.
        $gpuName = (Get-CimInstance Win32_VideoController -ErrorAction SilentlyContinue |
            Where-Object { $_.Name -match 'NVIDIA' } | Select-Object -First 1).Name
        $needsFsr = ($FgType -eq 'fsr') -or ($gpuName -notmatch 'RTX\s*4[0-9]\d\d|RTX\s*5[0-9]\d\d')
        if ($needsFsr) {
            $fetchAmd = Join-Path $PSScriptRoot 'get-amd-fsr.ps1'
            if (Test-Path -LiteralPath $fetchAmd) {
                Write-Host 'Preparing AMD FidelityFX FSR 3 files from the official AMD repository ...'
                try { & $fetchAmd -To $fx }
                catch { Write-Warning "AMD FSR files could not be prepared: $($_.Exception.Message)" }
            }
        } else {
            Write-Host "AMD FSR is an optional fallback. This NVIDIA GPU uses DLSS Frame Generation; no FSR download needed."
        }
    }
    if ($FgType -eq 'fsr') { $settings.Remove('VICTORY_FRAMEGEN') }
    if (-not $settings.VICTORY_FRAMEGEN_X) { $settings.VICTORY_FRAMEGEN_X = if ($FrameGen) { [string]$timesWanted } else { '0' } }
    if (-not $settings.VICTORY_TEXTURE_ROOM_PERCENT) { $settings.VICTORY_TEXTURE_ROOM_PERCENT = if ($FrameGen) { '80' } else { '86' } }
}
if ($fpsWanted -gt 0) { $settings.VICTORY_FRAME_INTERVAL_US = [string][int][math]::Round(1000000 / $fpsWanted) }
foreach ($k in $menu.Keys) {
    if ($k -like 'VICTORY_MENU_*') { continue }
    if ($menu[$k]) { $settings[$k] = $menu[$k] } else { $settings.Remove($k) }
}
foreach ($k in $More.Keys) { $settings[$k] = $More[$k] }
$console = if ($SeriesS) { 'series-s' } else { 'series-x' }
# For the menu: what it shows as the current choices, where it saves, and how it starts the game again
# (-More is not carried over a restart from the menu).
$settings.VICTORY_MENU_CONSOLE = $console
$settings.VICTORY_MENU_RES = $Res
$settings.VICTORY_MENU_DLSS = if ($settings.VICTORY_DLSS -eq '1') { $Dlss } else { 'off' }
$settings.VICTORY_MENU_FRAMEGEN = if ($settings.VICTORY_FRAMEGEN -eq '1' -or $settings.VICTORY_FSR_FRAMEGEN -eq '1') { [string]$settings.VICTORY_FRAMEGEN_X } else { '0' }
$settings.VICTORY_MENU_FG_TYPE = $FgType
$settings.VICTORY_MENU_FPS = [string]$fpsWanted
$settings.VICTORY_MENU_FILE = $menuFile
$settings.VICTORY_MENU_PLAY = $MyInvocation.MyCommand.Path
$settings.VICTORY_MENU_ARGS = "-Exe '$($Exe -replace "'", "''")' -Build $Build$(if ($FrameGenReady -and -not $NoFrameGenReady) { ' -FrameGenReady' })"

if (-not (Test-Path -LiteralPath $Exe)) { Write-Host "No $Exe."; return }
# Switches left over in this window are cleared; path settings stay (victory.toml gives them otherwise).
$paths = 'VICTORY_CONFIG', 'VICTORY_GAME_DIR', 'VICTORY_CACHE_DIR', 'VICTORY_DATA_DIR', 'VICTORY_STREAMLINE_DIR', 'VICTORY_FIDELITYFX_DIR'
Get-ChildItem Env:VICTORY_* -ErrorAction SilentlyContinue | Where-Object { $_.Name -notin $paths } | ForEach-Object { Remove-Item "Env:$($_.Name)" }
foreach ($k in $settings.Keys) { Set-Item "Env:$k" $settings[$k] }
if ($Warm) {
    $env:VICTORY_HOST_WAVE = '32'
    Write-Host 'Making ahead the pipelines earlier runs drew with, with this start''s switches. Do not play meanwhile.'
    Push-Location $repo
    try { & $victory warm --used } finally { Pop-Location }
    return
}

$logs = Join-Path $env:LOCALAPPDATA 'victory\logs'; New-Item -ItemType Directory -Force $logs | Out-Null
$log = Join-Path $logs ('victory-nvidia-{0:yyyyMMdd-HHmmss}.log' -f (Get-Date))
$writer = [IO.StreamWriter]::new($log, $false, [Text.UTF8Encoding]::new($false)); $writer.AutoFlush = $true
$writer.WriteLine("# console=$console build=$Build preload=$preload switches: " + (($settings.GetEnumerator() | Sort-Object Name | ForEach-Object { "$($_.Name)=$($_.Value)" }) -join ' '))
Write-Host "Log: $log"
Push-Location $repo   # victory.toml is read from here
try {
    if ($preload) {
        # With this start's switches (the translations depend on them); its lines go to the log too.
        Write-Host 'Preloading shaders before the game starts. This takes a while (see the lines below).'
        $began = Get-Date
        # (Split-Path -LiteralPath with -Parent: no such parameter set in Windows PowerShell 5.1.)
        & $victory preload ([IO.Path]::GetDirectoryName($Exe)) 2>&1 | ForEach-Object { $line = "$_"; $writer.WriteLine("# preload: $line"); $line }
        $how = if ($LASTEXITCODE -eq 0) { 'done' } else { "ended with code $LASTEXITCODE" }
        $said = 'Preload {0} after {1:N1} min. Starting the game.' -f $how, ((Get-Date) - $began).TotalMinutes
        $writer.WriteLine("# $said"); Write-Host $said
    }
}
finally { Pop-Location }
Push-Location $repo
# test_Matport: every line still goes to the log file, but the window shows only what is not
# INFO (warnings, errors, the start's notices): at 3-10 frames a second the game writes some 40
# INFO lines of 300-900 characters a frame, and scrolling them through the terminal and
# ForEach-Object's script block cost the 6-core CPU time the game needs. A filter is also
# much cheaper per line than ForEach-Object in Windows PowerShell 5.1.
filter Write-GameLine {
    $line = "$_"
    $writer.WriteLine($line)
    # (the level comes coloured: " INFO" then an escape code, or plain " INFO ")
    if ($line -cnotmatch ' INFO(\x1b|\s)') { $line }
}
try { & $victory run $Exe --console $console --execute 2>&1 | Write-GameLine }
finally { Pop-Location; $writer.Dispose() }

}
if (-not $frameGenXWasSpecified -and $menu['VICTORY_MENU_FRAMEGEN'] -match '^[2-6]
if (-not $fgTypeWasSpecified -and $menu['VICTORY_MENU_FG_TYPE'] -in 'auto', 'dlss', 'fsr') { $FgType = $menu['VICTORY_MENU_FG_TYPE'] }
if ($menu['VICTORY_MENU_FPS'] -match '^\d+$' -and [int]$menu['VICTORY_MENU_FPS'] -ge 1 -and [int]$menu['VICTORY_MENU_FPS'] -le 1000) { $fpsWanted = [int]$menu['VICTORY_MENU_FPS'] }
$settings = @{
    # Submission and copy machinery
    VICTORY_THIN = '1'; VICTORY_JOIN_PARTS = '8'; VICTORY_RELAY = '2'; VICTORY_RELAY_COPY = '1'; VICTORY_WIDE_BACK = '1'
    # test_Matport A/B (2026-11-28): card steps at stage 1 saved the 7 ms of planning but brought back
    # 26 ms a frame of waiting for flights (submitting thread 66 -> 83 ms, 15:27 run): stays at 2.
    VICTORY_CARD_REHASH_RUNS = '1'; VICTORY_JOIN_COPIES = '1'; VICTORY_CARD_STEPS = '2'; VICTORY_CARD_AWAKE = '1'
    VICTORY_CARD_BUFFERS_MIN_KB = '64'; VICTORY_INDIRECT_WINDOW = '1'; VICTORY_INDIRECT_BATCH = '2'
    VICTORY_UPLOAD_AHEAD = '1'; VICTORY_SHOW_AFTER = '1'; VICTORY_MAP_THREADS = '1'
    # Shader writes into big write-combined copies stay on the card (-5 ms a frame)
    VICTORY_WC_NO_BACK = '1'; VICTORY_WC_NO_BACK_MIN_KB = '1024'
    # The title's page-mapping copies kept without Windows views (no cutscene freezes at scene cuts)
    VICTORY_SOFT_VIEWS = 'copies'
    # Textures: pool with no blocks made ahead, 16 ms a pass, no catch-up, levels not on demand (sharp)
    VICTORY_TEXTURE_POOL = '1'; VICTORY_RIPE_BLOCKS = '0'; VICTORY_TEXTURE_NO_WAIT = '1'; VICTORY_TEXTURE_CATCHUP = '0'
    VICTORY_TEXTURE_STAGE_MS = '16'; VICTORY_LEVELS_ON_DEMAND = '0'
    VICTORY_PRELUDE_UPLOADS = '1'; VICTORY_SHOW_NEW_LATER = '1'; VICTORY_POOL_SMALL = '0'; VICTORY_TABLED_REREAD = '1'
    VICTORY_QUEUE_HOST_TEXTURES = '0'
    # Descriptor heaps' records
    VICTORY_HEAP_SYNC_FIRST = '1'; VICTORY_SYNC_IN_PLACE = '1'; VICTORY_SPANS_QUICK = '1'; VICTORY_SYNC_FINE = '1'
    VICTORY_HEAP_SYNC_AT_SUBMIT = '1'
    # Light without the title's ray tracing: an estimate of indirect light and of reflections
    # test_Matport (2026-11-28 13:11 run): faces went black in dim rooms, where little light comes
    # back from the surfaces the estimate starts from: 1.0 in place of 0.8, and the creases'
    # shade (eye sockets, the face's folds) at 0.6 of its strength in place of 1.0.
    VICTORY_AMBIENT = '1.0'; VICTORY_AMBIENT_AIR = '1.5'; VICTORY_AMBIENT_SPECULAR = '1'
    VICTORY_AMBIENT_SHADE = '0.6'
    # The title's two water light programs left out (5dc3b25986622949, 6f225b641c5b0708): from
    # the boat on they drew the dark square tiles on the sea of the 13:11 run, and cost about 15 ms
    # of the card a frame (README). The water is then a little darker and bluer.
    VICTORY_WATER_LIGHT = '0'
    # Pixel programs keep the console's early depth test
    VICTORY_EARLY_DEPTH = '1'
    # Left out: the decal heap's defragmentation (5.6 ms of GPU a frame) and the heat-haze pass (smeared blocks)
    VICTORY_LEAVE_OUT = '02384a60fda6f2d0,731a39171b568298'
    # Pipelines the title makes are written down, so `victory warm` can make them ahead
    VICTORY_PIPELINE_BOOK = '1'
    # Memory stack (skornuta): unused texture slots given back, old allocators taken anew, small buffers packed
    VICTORY_SLOT_EVICT = '1'
    VICTORY_ALLOCATOR_TRIM = '1'
    VICTORY_BUDGET_PACK = '1'
    # --- test_Matport: a 6-core CPU (Ryzen 5 3600, 12 threads), log of 2026-11-27 22:54 ---
    # New memory resident as it is made: 735,000 MakeResident calls took 434 s of a 24-minute run.
    VICTORY_WAIT_RESIDENT = 'mapped'
    # The refreshes of a submission (about 8,000 a frame, 20-24 ms of the submitting thread, the
    # frame's critical path) run on the wide threads, 4 here by default; the timeline of 14:57 had
    # the list threads idle about a third of the frame meanwhile, waiting for that thread. 6.
    VICTORY_WIDE_THREADS = '6'
    # Renderer port #1 (port.rs): the title's 174 MB graphics heap (its ring of constants, what the
    # skinning passes write) used in place, read and written by the card where the title has it, in
    # place of a host copy refreshed, compared and fetched back every frame (17 MB a frame in ~600
    # pieces, port.rs). The city's 54 MB a frame of refreshes (16:18 run) are the frame's cost.
    # OFF after the 17:25 city run: no copies of the heap, steadier picture, but ~18,000 constant
    # fills a frame read out of it on the CPU waited for flights: 134 ms a frame, 6 fps. Needs the
    # port's constant-buffer part (VIctory-NV-belobug's VICTORY_PORT_CBV) first.
    # Measured (17:40 run): of ~13,000 such fills a frame only 4 % start on 256 bytes (the rest on
    # 16, the console's rule), so constant buffer views in place would spare few of them.
    # On again with the two switches below: the port's waits (17:25 run, 'title memory read'
    # 107 ms a frame) came from submissions refused because a fill read what a title copy at its
    # place in a list writes (0.93 a frame), each waiting for every flight to land.
    # OFF after the 18:08 run: the heap in place lives in system memory (no Resizable BAR, PCIe 3.0 x8),
    # so shaders read constants over the bus: card 97% busy, 91 ms a frame on the GPU (14 without), 5.6 fps vs 10.
    # VICTORY_PORT_CONSTANTS = '1'
    # Such fills done on the card out of the bytes the copy reads, not the submission refused
    # (card_steps.rs: 9-14 ms a frame of waiting in the boat cutscene on an RTX 4070 SUPER).
    VICTORY_PLACED_READS = '1'
    # A copy at its place only in the way of what stands behind it in the lists (card_steps.rs:
    # refused submissions stood 40-60 ms until the flights landed, run n19).
    VICTORY_PLACED_ORDER = '1'
    # The title's write faults open a guarded block without waiting for the guards' lock (watch.rs
    # `unlocked`): in the city its threads waited 61-71 ms a frame for it, all threads ~140 ms
    # (diag run 18:47 of 2026-11-28, 397 faults a frame).
    # OFF after the 19:03 run: 8.9 fps, 116 ms/frame against 9.6 and 107 (18:15), same route.
    # VICTORY_FAULT_UNLOCKED = '1'
    # Blocks the title writes again and again stay open 50 ms and are copied at each refresh,
    # without a fault or a change of protection (watch.rs `hot`): 487 blocks made read-only and
    # ~400 faults a frame in that run.
    # OFF after the 18:57 run: 65 MB copied a frame against 52, 8.6 fps against 9.6 (18:15).
    # VICTORY_GUARD_HOT = '50'
    # Fills that read the port's memory done on the card from it (host/card_steps.rs `fill_holder`):
    # the one refusal left in the 17:50 run, 'no host copy holds all of it', 0.9 a frame, each
    # waiting 81-137 ms for every flight to land.
    # VICTORY_PORT_FILLS = '1'
    # OFF after the 15:38 run: threads taking queued parts between their refreshes (shadow.rs
    # `wide_help`) changed nothing measurable: 0.63 ms of refresh per MB copied against 0.60.
    # VICTORY_WIDE_HELP = '1'
    # The driver's background recompiling took about 2.5 cores all the time (VIctory-NV-belobug).
    VICTORY_D3D12_BACKGROUND = '0'
    # Threads of ours: 8 translating + 8 pipeline workers + 4 wide + 3 landing on 12 hardware
    # threads, beside the title's own. Fewer, so the submitting thread and the title get cores.
    VICTORY_PIPELINE_WORKERS = '4'
    VICTORY_THIN_THREADS = '6'
    # Wave64 compute programs NVIDIA's 32-lane waves refuse run with two console lanes per card
    # lane (ported from VIctory-NV-belobug): 6b82bc7d22016cb5 and a10179ab7eda0dc3 were dropped
    # in every run of 2026-11-28 (926c46bab3b86bd6, the underwater picture, 2026.11.28.01 fixes
    # its own way; this is tried after that).
    VICTORY_WAVE64_PAIRED = '1'
    # Colours pixel programs write that are NaN or infinite are written as 0: one such pixel,
    # spread by blur, the temporal passes and DLSS, flickers black on skin and clothes and rings
    # objects in the water (2026-11-28 12:04 run). The black-blob scrub of the older NVIDIA fork,
    # which did not come over to the foxhound base, in the translator.
    VICTORY_COLOR_FINITE = '1'
    # A slot the title writes with another texture of the same dimension goes on showing the
    # old one until the new one is up (default 1: only the same texture moved or resized). In the
    # 12:04 run 2,875 such slots read zeros (black) meanwhile, frames at a time, as characters
    # moved. (251,255 changed dimension: those cannot show the old view and still read zeros.)
    VICTORY_KEEP_SHOWN = '2'
}
if (-not $SeriesS) {
    if ($Res -eq '1440') { $settings.VICTORY_NATIVE_1440P = '1' }
    elseif ($Res -eq '1080to1440') { $settings.VICTORY_RENDER_1080P = '1' }
} else {
    # test_Matport: the room the texture queue keeps for render targets not made yet is sized for
    # Series X at 1440p (3,072 MB, given up once the targets hold half of it). On Series S the
    # targets level off at about 1.2 GB, never half: in the 13:23 run 1.9-2.9 GB stayed kept for
    # targets that never came and the queue said "no room, new textures wait" from the opening
    # cutscene to the end (faces and scenery late). 1,536 MB, given up 8 s after they settle.
    $settings.VICTORY_CARD_ROOM_FOR_TARGETS_MB = '1536'
    $settings.VICTORY_CARD_ROOM_FOR_TARGETS_SETTLE_MS = '8000'
    # 13:38 run (50 min, Series S): the card stood full (6.2 of 6.36 GB the system gave it) and the
    # texture queue said "no room" for most of the run, a few tens of MB short; card copies of title
    # buffers held about 966 MB of their 1,283 MB ceiling while the card was half idle. Capped at
    # 768 MB, so that textures (items that showed black or not at all) get the rest; buffers past it
    # are read from the PC's memory.
    # OFF after the 14:31-15:11 runs: with card copies of title buffers capped, the ones shaders
    # write stayed in the PC's memory and were snapshotted at every submission: 'submit: snapshots'
    # went from 0.0 to 17-18 ms a frame on the submitting thread, the frame's critical path.
    # $settings.VICTORY_CARD_BUFFERS_MB = '768'
    # Back on with VICTORY_CARD_ALL=1 (test 2026-11-28 16:0x): a copy past the cap gets its card
    # side in the PC's memory (shadow.rs `card_for`): it keeps two sides, so shaders' writes are
    # compared on the card and nothing is snapshotted, while the card's own memory goes to textures.
    # OFF after the 17:16 city run: waiting for flights 11 -> 31 ms, the submitting thread 101 -> 133
    # ms a frame, textures still short of room 60 % of the time, and white specks on floors.
    # $settings.VICTORY_CARD_BUFFERS_MB = '768'
    # $settings.VICTORY_CARD_ALL = '1'
    # 14:31 run, opening cutscene: 13,000-27,000 textures queued, up to 14,000 of them due, the
    # oldest waiting 90-200 frames (10-20 s) with room on the card: the pass stops at 16 ms a frame.
    # Catch-up on: while 1,024 or more are due the pass gets three times the time and bytes (48 ms),
    # so a scene's first textures drain in fewer frames; in play, with few due, nothing changes.
    $settings.VICTORY_TEXTURE_CATCHUP = '1'
}
# Normal players get the already-built Windows executable from this project's
# rolling GitHub release. Rust/MSVC are only needed for a source or diagnostics build.
$victory = Join-Path $repo "target\$Build\victory.exe"
if (-not (Test-Path $victory)) {
    if ($Build -eq 'release') {
        try {
            & (Join-Path $PSScriptRoot 'get-victory-binary.ps1') -Destination $victory
        } catch {
            Write-Warning "Could not download the prebuilt runtime: $($_.Exception.Message)"
        }
    }
    if (-not (Test-Path $victory)) {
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
            if ($Build -eq 'diag') { cargo build --locked --profile diag -p victory --features diagnostics }
            else { cargo build --release --locked -p victory }
        } finally { Pop-Location }
        if (-not (Test-Path $victory)) { Write-Host "The build did not make $victory."; return }
    }
}

if ($Dlss -ne 'off') {
    # Check/fetch NVIDIA's official files on every normal game start. The fetcher is quick when
    # everything is already present; otherwise it downloads only what is missing and verifies
    # Authenticode signatures before the files can be used.
    $sl = if ($env:VICTORY_STREAMLINE_DIR) { $env:VICTORY_STREAMLINE_DIR } else { Join-Path $repo 'nvidia-sdk\Streamline\bin\x64' }
    if (-not $env:VICTORY_STREAMLINE_DIR) {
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
        $settings.VICTORY_DLSS = '1'; $settings.VICTORY_DLSS_MODE = $Dlss; $settings.VICTORY_STREAMLINE_DIR = $sl
        if ($FrameGen) { $settings.VICTORY_FRAMEGEN = '1'; $settings.VICTORY_FRAMEGEN_X = [string]$timesWanted }
        elseif ($FrameGenReady -and -not $NoFrameGenReady) { $settings.VICTORY_FRAMEGEN = '1'; $settings.VICTORY_FRAMEGEN_X = '0' }   # ready, off
        # Frame generation takes 1.5 to 2 GB of the card's memory, which the layer otherwise fills with textures up
        # to nine tenths of its budget (on a 12 GB card it then ran out: no generated frames). On from the start, it
        # is left a fifth of the budget; ready but off, a little less is held back.
        if ($settings.VICTORY_FRAMEGEN -eq '1') { $settings.VICTORY_TEXTURE_ROOM_PERCENT = if ($FrameGen) { '80' } else { '86' } }
    } else {
        Write-Host ("NVIDIA DLSS unavailable: missing {0}. The game will start without DLSS/frame generation." -f ($missingNvidiaDlls -join ', '))
        if ($env:VICTORY_STREAMLINE_DIR) { Write-Host "Check VICTORY_STREAMLINE_DIR: $sl" }
    }
}
# AMD FSR 3 frame generation: made ready as DLSS Frame Generation is (on, or ready and off for the F1 menu).
# auto: the layer uses it only where DLSS Frame Generation does not run; fsr: DLSS Frame Generation is not asked.
if ($FgType -ne 'dlss' -and ($FrameGen -or ($FrameGenReady -and -not $NoFrameGenReady))) {
    $fx = if ($env:VICTORY_FIDELITYFX_DIR) { $env:VICTORY_FIDELITYFX_DIR } else { Join-Path $repo 'amd-sdk\FidelityFX\bin' }
    # Asked whatever is here: the layer checks the files and the card, and the start's notice (on the picture for
    # its first 30 s, and in this window) says what runs and why not. On Series X without DLSS it stays off: the
    # title's own upscaling, which it needs, takes the Series S sizes only.
    $settings.VICTORY_FSR_FRAMEGEN = '1'; $settings.VICTORY_FIDELITYFX_DIR = $fx
    if (-not (Test-Path (Join-Path $fx 'amd_fidelityfx_framegeneration_dx12.dll'))) {
        # Download AMD's official FidelityFX files automatically only when FSR is explicitly selected,
        # or when this GPU cannot use NVIDIA DLSS Frame Generation. RTX 40/50 users do not fetch
        # an unused 30 MB package on every fresh installation.
        $gpuName = (Get-CimInstance Win32_VideoController -ErrorAction SilentlyContinue |
            Where-Object { $_.Name -match 'NVIDIA' } | Select-Object -First 1).Name
        $needsFsr = ($FgType -eq 'fsr') -or ($gpuName -notmatch 'RTX\s*4[0-9]\d\d|RTX\s*5[0-9]\d\d')
        if ($needsFsr) {
            $fetchAmd = Join-Path $PSScriptRoot 'get-amd-fsr.ps1'
            if (Test-Path -LiteralPath $fetchAmd) {
                Write-Host 'Preparing AMD FidelityFX FSR 3 files from the official AMD repository ...'
                try { & $fetchAmd -To $fx }
                catch { Write-Warning "AMD FSR files could not be prepared: $($_.Exception.Message)" }
            }
        } else {
            Write-Host "AMD FSR is an optional fallback. This NVIDIA GPU uses DLSS Frame Generation; no FSR download needed."
        }
    }
    if ($FgType -eq 'fsr') { $settings.Remove('VICTORY_FRAMEGEN') }
    if (-not $settings.VICTORY_FRAMEGEN_X) { $settings.VICTORY_FRAMEGEN_X = if ($FrameGen) { [string]$timesWanted } else { '0' } }
    if (-not $settings.VICTORY_TEXTURE_ROOM_PERCENT) { $settings.VICTORY_TEXTURE_ROOM_PERCENT = if ($FrameGen) { '80' } else { '86' } }
}
if ($fpsWanted -gt 0) { $settings.VICTORY_FRAME_INTERVAL_US = [string][int][math]::Round(1000000 / $fpsWanted) }
foreach ($k in $menu.Keys) {
    if ($k -like 'VICTORY_MENU_*') { continue }
    if ($menu[$k]) { $settings[$k] = $menu[$k] } else { $settings.Remove($k) }
}
foreach ($k in $More.Keys) { $settings[$k] = $More[$k] }
$console = if ($SeriesS) { 'series-s' } else { 'series-x' }
# For the menu: what it shows as the current choices, where it saves, and how it starts the game again
# (-More is not carried over a restart from the menu).
$settings.VICTORY_MENU_CONSOLE = $console
$settings.VICTORY_MENU_RES = $Res
$settings.VICTORY_MENU_DLSS = if ($settings.VICTORY_DLSS -eq '1') { $Dlss } else { 'off' }
$settings.VICTORY_MENU_FRAMEGEN = if ($settings.VICTORY_FRAMEGEN -eq '1' -or $settings.VICTORY_FSR_FRAMEGEN -eq '1') { [string]$settings.VICTORY_FRAMEGEN_X } else { '0' }
$settings.VICTORY_MENU_FG_TYPE = $FgType
$settings.VICTORY_MENU_FPS = [string]$fpsWanted
$settings.VICTORY_MENU_FILE = $menuFile
$settings.VICTORY_MENU_PLAY = $MyInvocation.MyCommand.Path
$settings.VICTORY_MENU_ARGS = "-Exe '$($Exe -replace "'", "''")' -Build $Build$(if ($FrameGenReady -and -not $NoFrameGenReady) { ' -FrameGenReady' })"

if (-not (Test-Path -LiteralPath $Exe)) { Write-Host "No $Exe."; return }
# Switches left over in this window are cleared; path settings stay (victory.toml gives them otherwise).
$paths = 'VICTORY_CONFIG', 'VICTORY_GAME_DIR', 'VICTORY_CACHE_DIR', 'VICTORY_DATA_DIR', 'VICTORY_STREAMLINE_DIR', 'VICTORY_FIDELITYFX_DIR'
Get-ChildItem Env:VICTORY_* -ErrorAction SilentlyContinue | Where-Object { $_.Name -notin $paths } | ForEach-Object { Remove-Item "Env:$($_.Name)" }
foreach ($k in $settings.Keys) { Set-Item "Env:$k" $settings[$k] }
if ($Warm) {
    $env:VICTORY_HOST_WAVE = '32'
    Write-Host 'Making ahead the pipelines earlier runs drew with, with this start''s switches. Do not play meanwhile.'
    Push-Location $repo
    try { & $victory warm --used } finally { Pop-Location }
    return
}

$logs = Join-Path $env:LOCALAPPDATA 'victory\logs'; New-Item -ItemType Directory -Force $logs | Out-Null
$log = Join-Path $logs ('victory-nvidia-{0:yyyyMMdd-HHmmss}.log' -f (Get-Date))
$writer = [IO.StreamWriter]::new($log, $false, [Text.UTF8Encoding]::new($false)); $writer.AutoFlush = $true
$writer.WriteLine("# console=$console build=$Build preload=$preload switches: " + (($settings.GetEnumerator() | Sort-Object Name | ForEach-Object { "$($_.Name)=$($_.Value)" }) -join ' '))
Write-Host "Log: $log"
Push-Location $repo   # victory.toml is read from here
try {
    if ($preload) {
        # With this start's switches (the translations depend on them); its lines go to the log too.
        Write-Host 'Preloading shaders before the game starts. This takes a while (see the lines below).'
        $began = Get-Date
        # (Split-Path -LiteralPath with -Parent: no such parameter set in Windows PowerShell 5.1.)
        & $victory preload ([IO.Path]::GetDirectoryName($Exe)) 2>&1 | ForEach-Object { $line = "$_"; $writer.WriteLine("# preload: $line"); $line }
        $how = if ($LASTEXITCODE -eq 0) { 'done' } else { "ended with code $LASTEXITCODE" }
        $said = 'Preload {0} after {1:N1} min. Starting the game.' -f $how, ((Get-Date) - $began).TotalMinutes
        $writer.WriteLine("# $said"); Write-Host $said
    }
}
finally { Pop-Location }
Push-Location $repo
# test_Matport: every line still goes to the log file, but the window shows only what is not
# INFO (warnings, errors, the start's notices): at 3-10 frames a second the game writes some 40
# INFO lines of 300-900 characters a frame, and scrolling them through the terminal and
# ForEach-Object's script block cost the 6-core CPU time the game needs. A filter is also
# much cheaper per line than ForEach-Object in Windows PowerShell 5.1.
filter Write-GameLine {
    $line = "$_"
    $writer.WriteLine($line)
    # (the level comes coloured: " INFO" then an escape code, or plain " INFO ")
    if ($line -cnotmatch ' INFO(\x1b|\s)') { $line }
}
try { & $victory run $Exe --console $console --execute 2>&1 | Write-GameLine }
finally { Pop-Location; $writer.Dispose() }
) { $timesWanted = [int]$menu['VICTORY_MENU_FRAMEGEN'] }
if (-not $fgTypeWasSpecified -and $menu['VICTORY_MENU_FG_TYPE'] -in 'auto', 'dlss', 'fsr') { $FgType = $menu['VICTORY_MENU_FG_TYPE'] }
if ($menu['VICTORY_MENU_FPS'] -match '^\d+$' -and [int]$menu['VICTORY_MENU_FPS'] -ge 1 -and [int]$menu['VICTORY_MENU_FPS'] -le 1000) { $fpsWanted = [int]$menu['VICTORY_MENU_FPS'] }
$settings = @{
    # Submission and copy machinery
    VICTORY_THIN = '1'; VICTORY_JOIN_PARTS = '8'; VICTORY_RELAY = '2'; VICTORY_RELAY_COPY = '1'; VICTORY_WIDE_BACK = '1'
    # test_Matport A/B (2026-11-28): card steps at stage 1 saved the 7 ms of planning but brought back
    # 26 ms a frame of waiting for flights (submitting thread 66 -> 83 ms, 15:27 run): stays at 2.
    VICTORY_CARD_REHASH_RUNS = '1'; VICTORY_JOIN_COPIES = '1'; VICTORY_CARD_STEPS = '2'; VICTORY_CARD_AWAKE = '1'
    VICTORY_CARD_BUFFERS_MIN_KB = '64'; VICTORY_INDIRECT_WINDOW = '1'; VICTORY_INDIRECT_BATCH = '2'
    VICTORY_UPLOAD_AHEAD = '1'; VICTORY_SHOW_AFTER = '1'; VICTORY_MAP_THREADS = '1'
    # Shader writes into big write-combined copies stay on the card (-5 ms a frame)
    VICTORY_WC_NO_BACK = '1'; VICTORY_WC_NO_BACK_MIN_KB = '1024'
    # The title's page-mapping copies kept without Windows views (no cutscene freezes at scene cuts)
    VICTORY_SOFT_VIEWS = 'copies'
    # Textures: pool with no blocks made ahead, 16 ms a pass, no catch-up, levels not on demand (sharp)
    VICTORY_TEXTURE_POOL = '1'; VICTORY_RIPE_BLOCKS = '0'; VICTORY_TEXTURE_NO_WAIT = '1'; VICTORY_TEXTURE_CATCHUP = '0'
    VICTORY_TEXTURE_STAGE_MS = '16'; VICTORY_LEVELS_ON_DEMAND = '0'
    VICTORY_PRELUDE_UPLOADS = '1'; VICTORY_SHOW_NEW_LATER = '1'; VICTORY_POOL_SMALL = '0'; VICTORY_TABLED_REREAD = '1'
    VICTORY_QUEUE_HOST_TEXTURES = '0'
    # Descriptor heaps' records
    VICTORY_HEAP_SYNC_FIRST = '1'; VICTORY_SYNC_IN_PLACE = '1'; VICTORY_SPANS_QUICK = '1'; VICTORY_SYNC_FINE = '1'
    VICTORY_HEAP_SYNC_AT_SUBMIT = '1'
    # Light without the title's ray tracing: an estimate of indirect light and of reflections
    # test_Matport (2026-11-28 13:11 run): faces went black in dim rooms, where little light comes
    # back from the surfaces the estimate starts from: 1.0 in place of 0.8, and the creases'
    # shade (eye sockets, the face's folds) at 0.6 of its strength in place of 1.0.
    VICTORY_AMBIENT = '1.0'; VICTORY_AMBIENT_AIR = '1.5'; VICTORY_AMBIENT_SPECULAR = '1'
    VICTORY_AMBIENT_SHADE = '0.6'
    # The title's two water light programs left out (5dc3b25986622949, 6f225b641c5b0708): from
    # the boat on they drew the dark square tiles on the sea of the 13:11 run, and cost about 15 ms
    # of the card a frame (README). The water is then a little darker and bluer.
    VICTORY_WATER_LIGHT = '0'
    # Pixel programs keep the console's early depth test
    VICTORY_EARLY_DEPTH = '1'
    # Left out: the decal heap's defragmentation (5.6 ms of GPU a frame) and the heat-haze pass (smeared blocks)
    VICTORY_LEAVE_OUT = '02384a60fda6f2d0,731a39171b568298'
    # Pipelines the title makes are written down, so `victory warm` can make them ahead
    VICTORY_PIPELINE_BOOK = '1'
    # Memory stack (skornuta): unused texture slots given back, old allocators taken anew, small buffers packed
    VICTORY_SLOT_EVICT = '1'
    VICTORY_ALLOCATOR_TRIM = '1'
    VICTORY_BUDGET_PACK = '1'
    # --- test_Matport: a 6-core CPU (Ryzen 5 3600, 12 threads), log of 2026-11-27 22:54 ---
    # New memory resident as it is made: 735,000 MakeResident calls took 434 s of a 24-minute run.
    VICTORY_WAIT_RESIDENT = 'mapped'
    # The refreshes of a submission (about 8,000 a frame, 20-24 ms of the submitting thread, the
    # frame's critical path) run on the wide threads, 4 here by default; the timeline of 14:57 had
    # the list threads idle about a third of the frame meanwhile, waiting for that thread. 6.
    VICTORY_WIDE_THREADS = '6'
    # Renderer port #1 (port.rs): the title's 174 MB graphics heap (its ring of constants, what the
    # skinning passes write) used in place, read and written by the card where the title has it, in
    # place of a host copy refreshed, compared and fetched back every frame (17 MB a frame in ~600
    # pieces, port.rs). The city's 54 MB a frame of refreshes (16:18 run) are the frame's cost.
    # OFF after the 17:25 city run: no copies of the heap, steadier picture, but ~18,000 constant
    # fills a frame read out of it on the CPU waited for flights: 134 ms a frame, 6 fps. Needs the
    # port's constant-buffer part (VIctory-NV-belobug's VICTORY_PORT_CBV) first.
    # Measured (17:40 run): of ~13,000 such fills a frame only 4 % start on 256 bytes (the rest on
    # 16, the console's rule), so constant buffer views in place would spare few of them.
    # On again with the two switches below: the port's waits (17:25 run, 'title memory read'
    # 107 ms a frame) came from submissions refused because a fill read what a title copy at its
    # place in a list writes (0.93 a frame), each waiting for every flight to land.
    # OFF after the 18:08 run: the heap in place lives in system memory (no Resizable BAR, PCIe 3.0 x8),
    # so shaders read constants over the bus: card 97% busy, 91 ms a frame on the GPU (14 without), 5.6 fps vs 10.
    # VICTORY_PORT_CONSTANTS = '1'
    # Such fills done on the card out of the bytes the copy reads, not the submission refused
    # (card_steps.rs: 9-14 ms a frame of waiting in the boat cutscene on an RTX 4070 SUPER).
    VICTORY_PLACED_READS = '1'
    # A copy at its place only in the way of what stands behind it in the lists (card_steps.rs:
    # refused submissions stood 40-60 ms until the flights landed, run n19).
    VICTORY_PLACED_ORDER = '1'
    # The title's write faults open a guarded block without waiting for the guards' lock (watch.rs
    # `unlocked`): in the city its threads waited 61-71 ms a frame for it, all threads ~140 ms
    # (diag run 18:47 of 2026-11-28, 397 faults a frame).
    # OFF after the 19:03 run: 8.9 fps, 116 ms/frame against 9.6 and 107 (18:15), same route.
    # VICTORY_FAULT_UNLOCKED = '1'
    # Blocks the title writes again and again stay open 50 ms and are copied at each refresh,
    # without a fault or a change of protection (watch.rs `hot`): 487 blocks made read-only and
    # ~400 faults a frame in that run.
    # OFF after the 18:57 run: 65 MB copied a frame against 52, 8.6 fps against 9.6 (18:15).
    # VICTORY_GUARD_HOT = '50'
    # Fills that read the port's memory done on the card from it (host/card_steps.rs `fill_holder`):
    # the one refusal left in the 17:50 run, 'no host copy holds all of it', 0.9 a frame, each
    # waiting 81-137 ms for every flight to land.
    # VICTORY_PORT_FILLS = '1'
    # OFF after the 15:38 run: threads taking queued parts between their refreshes (shadow.rs
    # `wide_help`) changed nothing measurable: 0.63 ms of refresh per MB copied against 0.60.
    # VICTORY_WIDE_HELP = '1'
    # The driver's background recompiling took about 2.5 cores all the time (VIctory-NV-belobug).
    VICTORY_D3D12_BACKGROUND = '0'
    # Threads of ours: 8 translating + 8 pipeline workers + 4 wide + 3 landing on 12 hardware
    # threads, beside the title's own. Fewer, so the submitting thread and the title get cores.
    VICTORY_PIPELINE_WORKERS = '4'
    VICTORY_THIN_THREADS = '6'
    # Wave64 compute programs NVIDIA's 32-lane waves refuse run with two console lanes per card
    # lane (ported from VIctory-NV-belobug): 6b82bc7d22016cb5 and a10179ab7eda0dc3 were dropped
    # in every run of 2026-11-28 (926c46bab3b86bd6, the underwater picture, 2026.11.28.01 fixes
    # its own way; this is tried after that).
    VICTORY_WAVE64_PAIRED = '1'
    # Colours pixel programs write that are NaN or infinite are written as 0: one such pixel,
    # spread by blur, the temporal passes and DLSS, flickers black on skin and clothes and rings
    # objects in the water (2026-11-28 12:04 run). The black-blob scrub of the older NVIDIA fork,
    # which did not come over to the foxhound base, in the translator.
    VICTORY_COLOR_FINITE = '1'
    # A slot the title writes with another texture of the same dimension goes on showing the
    # old one until the new one is up (default 1: only the same texture moved or resized). In the
    # 12:04 run 2,875 such slots read zeros (black) meanwhile, frames at a time, as characters
    # moved. (251,255 changed dimension: those cannot show the old view and still read zeros.)
    VICTORY_KEEP_SHOWN = '2'
}
if (-not $SeriesS) {
    if ($Res -eq '1440') { $settings.VICTORY_NATIVE_1440P = '1' }
    elseif ($Res -eq '1080to1440') { $settings.VICTORY_RENDER_1080P = '1' }
} else {
    # test_Matport: the room the texture queue keeps for render targets not made yet is sized for
    # Series X at 1440p (3,072 MB, given up once the targets hold half of it). On Series S the
    # targets level off at about 1.2 GB, never half: in the 13:23 run 1.9-2.9 GB stayed kept for
    # targets that never came and the queue said "no room, new textures wait" from the opening
    # cutscene to the end (faces and scenery late). 1,536 MB, given up 8 s after they settle.
    $settings.VICTORY_CARD_ROOM_FOR_TARGETS_MB = '1536'
    $settings.VICTORY_CARD_ROOM_FOR_TARGETS_SETTLE_MS = '8000'
    # 13:38 run (50 min, Series S): the card stood full (6.2 of 6.36 GB the system gave it) and the
    # texture queue said "no room" for most of the run, a few tens of MB short; card copies of title
    # buffers held about 966 MB of their 1,283 MB ceiling while the card was half idle. Capped at
    # 768 MB, so that textures (items that showed black or not at all) get the rest; buffers past it
    # are read from the PC's memory.
    # OFF after the 14:31-15:11 runs: with card copies of title buffers capped, the ones shaders
    # write stayed in the PC's memory and were snapshotted at every submission: 'submit: snapshots'
    # went from 0.0 to 17-18 ms a frame on the submitting thread, the frame's critical path.
    # $settings.VICTORY_CARD_BUFFERS_MB = '768'
    # Back on with VICTORY_CARD_ALL=1 (test 2026-11-28 16:0x): a copy past the cap gets its card
    # side in the PC's memory (shadow.rs `card_for`): it keeps two sides, so shaders' writes are
    # compared on the card and nothing is snapshotted, while the card's own memory goes to textures.
    # OFF after the 17:16 city run: waiting for flights 11 -> 31 ms, the submitting thread 101 -> 133
    # ms a frame, textures still short of room 60 % of the time, and white specks on floors.
    # $settings.VICTORY_CARD_BUFFERS_MB = '768'
    # $settings.VICTORY_CARD_ALL = '1'
    # 14:31 run, opening cutscene: 13,000-27,000 textures queued, up to 14,000 of them due, the
    # oldest waiting 90-200 frames (10-20 s) with room on the card: the pass stops at 16 ms a frame.
    # Catch-up on: while 1,024 or more are due the pass gets three times the time and bytes (48 ms),
    # so a scene's first textures drain in fewer frames; in play, with few due, nothing changes.
    $settings.VICTORY_TEXTURE_CATCHUP = '1'
}
# Normal players get the already-built Windows executable from this project's
# rolling GitHub release. Rust/MSVC are only needed for a source or diagnostics build.
$victory = Join-Path $repo "target\$Build\victory.exe"
if (-not (Test-Path $victory)) {
    if ($Build -eq 'release') {
        try {
            & (Join-Path $PSScriptRoot 'get-victory-binary.ps1') -Destination $victory
        } catch {
            Write-Warning "Could not download the prebuilt runtime: $($_.Exception.Message)"
        }
    }
    if (-not (Test-Path $victory)) {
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
            if ($Build -eq 'diag') { cargo build --locked --profile diag -p victory --features diagnostics }
            else { cargo build --release --locked -p victory }
        } finally { Pop-Location }
        if (-not (Test-Path $victory)) { Write-Host "The build did not make $victory."; return }
    }
}

if ($Dlss -ne 'off') {
    # Check/fetch NVIDIA's official files on every normal game start. The fetcher is quick when
    # everything is already present; otherwise it downloads only what is missing and verifies
    # Authenticode signatures before the files can be used.
    $sl = if ($env:VICTORY_STREAMLINE_DIR) { $env:VICTORY_STREAMLINE_DIR } else { Join-Path $repo 'nvidia-sdk\Streamline\bin\x64' }
    if (-not $env:VICTORY_STREAMLINE_DIR) {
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
        $settings.VICTORY_DLSS = '1'; $settings.VICTORY_DLSS_MODE = $Dlss; $settings.VICTORY_STREAMLINE_DIR = $sl
        if ($FrameGen) { $settings.VICTORY_FRAMEGEN = '1'; $settings.VICTORY_FRAMEGEN_X = [string]$timesWanted }
        elseif ($FrameGenReady -and -not $NoFrameGenReady) { $settings.VICTORY_FRAMEGEN = '1'; $settings.VICTORY_FRAMEGEN_X = '0' }   # ready, off
        # Frame generation takes 1.5 to 2 GB of the card's memory, which the layer otherwise fills with textures up
        # to nine tenths of its budget (on a 12 GB card it then ran out: no generated frames). On from the start, it
        # is left a fifth of the budget; ready but off, a little less is held back.
        if ($settings.VICTORY_FRAMEGEN -eq '1') { $settings.VICTORY_TEXTURE_ROOM_PERCENT = if ($FrameGen) { '80' } else { '86' } }
    } else {
        Write-Host ("NVIDIA DLSS unavailable: missing {0}. The game will start without DLSS/frame generation." -f ($missingNvidiaDlls -join ', '))
        if ($env:VICTORY_STREAMLINE_DIR) { Write-Host "Check VICTORY_STREAMLINE_DIR: $sl" }
    }
}
# AMD FSR 3 frame generation: made ready as DLSS Frame Generation is (on, or ready and off for the F1 menu).
# auto: the layer uses it only where DLSS Frame Generation does not run; fsr: DLSS Frame Generation is not asked.
if ($FgType -ne 'dlss' -and ($FrameGen -or ($FrameGenReady -and -not $NoFrameGenReady))) {
    $fx = if ($env:VICTORY_FIDELITYFX_DIR) { $env:VICTORY_FIDELITYFX_DIR } else { Join-Path $repo 'amd-sdk\FidelityFX\bin' }
    # Asked whatever is here: the layer checks the files and the card, and the start's notice (on the picture for
    # its first 30 s, and in this window) says what runs and why not. On Series X without DLSS it stays off: the
    # title's own upscaling, which it needs, takes the Series S sizes only.
    $settings.VICTORY_FSR_FRAMEGEN = '1'; $settings.VICTORY_FIDELITYFX_DIR = $fx
    if (-not (Test-Path (Join-Path $fx 'amd_fidelityfx_framegeneration_dx12.dll'))) {
        # Download AMD's official FidelityFX files automatically only when FSR is explicitly selected,
        # or when this GPU cannot use NVIDIA DLSS Frame Generation. RTX 40/50 users do not fetch
        # an unused 30 MB package on every fresh installation.
        $gpuName = (Get-CimInstance Win32_VideoController -ErrorAction SilentlyContinue |
            Where-Object { $_.Name -match 'NVIDIA' } | Select-Object -First 1).Name
        $needsFsr = ($FgType -eq 'fsr') -or ($gpuName -notmatch 'RTX\s*4[0-9]\d\d|RTX\s*5[0-9]\d\d')
        if ($needsFsr) {
            $fetchAmd = Join-Path $PSScriptRoot 'get-amd-fsr.ps1'
            if (Test-Path -LiteralPath $fetchAmd) {
                Write-Host 'Preparing AMD FidelityFX FSR 3 files from the official AMD repository ...'
                try { & $fetchAmd -To $fx }
                catch { Write-Warning "AMD FSR files could not be prepared: $($_.Exception.Message)" }
            }
        } else {
            Write-Host "AMD FSR is an optional fallback. This NVIDIA GPU uses DLSS Frame Generation; no FSR download needed."
        }
    }
    if ($FgType -eq 'fsr') { $settings.Remove('VICTORY_FRAMEGEN') }
    if (-not $settings.VICTORY_FRAMEGEN_X) { $settings.VICTORY_FRAMEGEN_X = if ($FrameGen) { [string]$timesWanted } else { '0' } }
    if (-not $settings.VICTORY_TEXTURE_ROOM_PERCENT) { $settings.VICTORY_TEXTURE_ROOM_PERCENT = if ($FrameGen) { '80' } else { '86' } }
}
if ($fpsWanted -gt 0) { $settings.VICTORY_FRAME_INTERVAL_US = [string][int][math]::Round(1000000 / $fpsWanted) }
foreach ($k in $menu.Keys) {
    if ($k -like 'VICTORY_MENU_*') { continue }
    if ($menu[$k]) { $settings[$k] = $menu[$k] } else { $settings.Remove($k) }
}
foreach ($k in $More.Keys) { $settings[$k] = $More[$k] }
$console = if ($SeriesS) { 'series-s' } else { 'series-x' }
# For the menu: what it shows as the current choices, where it saves, and how it starts the game again
# (-More is not carried over a restart from the menu).
$settings.VICTORY_MENU_CONSOLE = $console
$settings.VICTORY_MENU_RES = $Res
$settings.VICTORY_MENU_DLSS = if ($settings.VICTORY_DLSS -eq '1') { $Dlss } else { 'off' }
$settings.VICTORY_MENU_FRAMEGEN = if ($settings.VICTORY_FRAMEGEN -eq '1' -or $settings.VICTORY_FSR_FRAMEGEN -eq '1') { [string]$settings.VICTORY_FRAMEGEN_X } else { '0' }
$settings.VICTORY_MENU_FG_TYPE = $FgType
$settings.VICTORY_MENU_FPS = [string]$fpsWanted
$settings.VICTORY_MENU_FILE = $menuFile
$settings.VICTORY_MENU_PLAY = $MyInvocation.MyCommand.Path
$settings.VICTORY_MENU_ARGS = "-Exe '$($Exe -replace "'", "''")' -Build $Build$(if ($FrameGenReady -and -not $NoFrameGenReady) { ' -FrameGenReady' })"

if (-not (Test-Path -LiteralPath $Exe)) { Write-Host "No $Exe."; return }
# Switches left over in this window are cleared; path settings stay (victory.toml gives them otherwise).
$paths = 'VICTORY_CONFIG', 'VICTORY_GAME_DIR', 'VICTORY_CACHE_DIR', 'VICTORY_DATA_DIR', 'VICTORY_STREAMLINE_DIR', 'VICTORY_FIDELITYFX_DIR'
Get-ChildItem Env:VICTORY_* -ErrorAction SilentlyContinue | Where-Object { $_.Name -notin $paths } | ForEach-Object { Remove-Item "Env:$($_.Name)" }
foreach ($k in $settings.Keys) { Set-Item "Env:$k" $settings[$k] }
if ($Warm) {
    $env:VICTORY_HOST_WAVE = '32'
    Write-Host 'Making ahead the pipelines earlier runs drew with, with this start''s switches. Do not play meanwhile.'
    Push-Location $repo
    try { & $victory warm --used } finally { Pop-Location }
    return
}

$logs = Join-Path $env:LOCALAPPDATA 'victory\logs'; New-Item -ItemType Directory -Force $logs | Out-Null
$log = Join-Path $logs ('victory-nvidia-{0:yyyyMMdd-HHmmss}.log' -f (Get-Date))
$writer = [IO.StreamWriter]::new($log, $false, [Text.UTF8Encoding]::new($false)); $writer.AutoFlush = $true
$writer.WriteLine("# console=$console build=$Build preload=$preload switches: " + (($settings.GetEnumerator() | Sort-Object Name | ForEach-Object { "$($_.Name)=$($_.Value)" }) -join ' '))
Write-Host "Log: $log"
Push-Location $repo   # victory.toml is read from here
try {
    if ($preload) {
        # With this start's switches (the translations depend on them); its lines go to the log too.
        Write-Host 'Preloading shaders before the game starts. This takes a while (see the lines below).'
        $began = Get-Date
        # (Split-Path -LiteralPath with -Parent: no such parameter set in Windows PowerShell 5.1.)
        & $victory preload ([IO.Path]::GetDirectoryName($Exe)) 2>&1 | ForEach-Object { $line = "$_"; $writer.WriteLine("# preload: $line"); $line }
        $how = if ($LASTEXITCODE -eq 0) { 'done' } else { "ended with code $LASTEXITCODE" }
        $said = 'Preload {0} after {1:N1} min. Starting the game.' -f $how, ((Get-Date) - $began).TotalMinutes
        $writer.WriteLine("# $said"); Write-Host $said
    }
}
finally { Pop-Location }
Push-Location $repo
# test_Matport: every line still goes to the log file, but the window shows only what is not
# INFO (warnings, errors, the start's notices): at 3-10 frames a second the game writes some 40
# INFO lines of 300-900 characters a frame, and scrolling them through the terminal and
# ForEach-Object's script block cost the 6-core CPU time the game needs. A filter is also
# much cheaper per line than ForEach-Object in Windows PowerShell 5.1.
filter Write-GameLine {
    $line = "$_"
    $writer.WriteLine($line)
    # (the level comes coloured: " INFO" then an escape code, or plain " INFO ")
    if ($line -cnotmatch ' INFO(\x1b|\s)') { $line }
}
try { & $victory run $Exe --console $console --execute 2>&1 | Write-GameLine }
finally { Pop-Location; $writer.Dispose() }
