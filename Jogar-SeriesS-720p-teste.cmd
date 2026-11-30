@echo off
rem Series S profile (720p inside), the title's own upscaler (DLSS refused the Series S size and the run crashed).
rem F3 shows FPS; F1 is the settings menu.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\play-nvidia.ps1" -SeriesS -Dlss off %*
pause
