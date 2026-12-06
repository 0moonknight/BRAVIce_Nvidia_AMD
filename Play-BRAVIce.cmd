@echo off
setlocal EnableExtensions DisableDelayedExpansion
if not "%~1"=="" if /i not "%~1"=="pareto-residency" (
  echo Usage: Play-BRAVIce.cmd pareto-residency 1>&2
  exit /b 2
)
if not defined BRAVICE_GAME_DIR set "BRAVICE_GAME_DIR=%~dp0..\GTA6.Xbox.v1.0.2.1"
if not exist "%BRAVICE_GAME_DIR%\game_scarlett_master.exe" (
  echo Set BRAVICE_GAME_DIR to your own dump folder containing game_scarlett_master.exe. 1>&2
  exit /b 2
)
set "runner=%~dp0victory-3d-rtx-pareto-residency.exe"
if not exist "%runner%" set "runner=%~dp0target\release\bravice.exe"
if not exist "%runner%" (
  echo Extract the Windows release or run cargo build --release --locked -p bravice. 1>&2
  exit /b 2
)
if not defined BRAVICE_AMBIENT_AIR set "BRAVICE_AMBIENT_AIR=1.5"
if not defined BRAVICE_CACHE_DIR set "BRAVICE_CACHE_DIR=%LOCALAPPDATA%\BRAVIce\cache-pareto"
if not defined BRAVICE_TEXTURE_NO_WAIT set "BRAVICE_TEXTURE_NO_WAIT=1"
if not defined BRAVICE_RELAY set "BRAVICE_RELAY=2"
if not defined BRAVICE_WIDE_BACK set "BRAVICE_WIDE_BACK=1"
if not defined BRAVICE_CARD_REHASH_RUNS set "BRAVICE_CARD_REHASH_RUNS=1"
if not defined BRAVICE_JOIN_COPIES set "BRAVICE_JOIN_COPIES=1"
if not defined BRAVICE_INDIRECT_WINDOW set "BRAVICE_INDIRECT_WINDOW=0"
if not defined BRAVICE_RELAY_COPY set "BRAVICE_RELAY_COPY=1"
if not defined BRAVICE_CARD_STEPS set "BRAVICE_CARD_STEPS=2"
if not defined BRAVICE_INDIRECT_BATCH set "BRAVICE_INDIRECT_BATCH=2"
if not defined BRAVICE_MAP_THREADS set "BRAVICE_MAP_THREADS=1"
if not defined BRAVICE_INDEX_HEAP_SPANS set "BRAVICE_INDEX_HEAP_SPANS=1"
if not defined BRAVICE_QUICK_FIND_WINDOWS set "BRAVICE_QUICK_FIND_WINDOWS=1"
if not defined BRAVICE_CARD_AWAKE set "BRAVICE_CARD_AWAKE=1"
if not defined BRAVICE_SHOW_AFTER set "BRAVICE_SHOW_AFTER=1"
if not defined BRAVICE_AMBIENT set "BRAVICE_AMBIENT=1.0"
if not defined BRAVICE_AMBIENT_SHADE set "BRAVICE_AMBIENT_SHADE=0.6"
if not defined BRAVICE_KEEP_SHOWN set "BRAVICE_KEEP_SHOWN=2"
if not defined BRAVICE_THIN set "BRAVICE_THIN=0"
if not defined BRAVICE_JOIN_PARTS set "BRAVICE_JOIN_PARTS=8"
if not defined BRAVICE_UPLOAD_AHEAD set "BRAVICE_UPLOAD_AHEAD=1"
if not defined BRAVICE_LEVELS_ON_DEMAND set "BRAVICE_LEVELS_ON_DEMAND=0"
if not defined BRAVICE_CARD_BUFFERS_MIN_KB set "BRAVICE_CARD_BUFFERS_MIN_KB=64"
if not defined BRAVICE_LOG if not defined RUST_LOG set "BRAVICE_LOG=warn"
"%runner%" run "%BRAVICE_GAME_DIR%\game_scarlett_master.exe" --console series-s --execute
exit /b %errorlevel%
