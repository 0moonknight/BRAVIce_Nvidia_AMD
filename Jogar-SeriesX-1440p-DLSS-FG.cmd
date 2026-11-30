@echo off
rem The setting that ran 12 minutes without a crash: Series X, 1440p, DLSS Performance, frame generation 2x.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\play-nvidia.ps1" -Res 1440 -Dlss performance -FrameGen -FrameGenX 2 %*
pause
