@echo off
rem Matport_iv_Nvidia: Series X profile with what the F1 menu saved (bravice-settings.txt:
rem DLAA, 1080 to 1440, frame generation 3x: the run that gave 15+ fps). F3: stats, F1: menu.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\play-nvidia.ps1" %*
pause
