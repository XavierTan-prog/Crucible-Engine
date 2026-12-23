@echo off
rem The one step after a Blender export: see refresh_animation.py. Double-click, or run from anywhere.
cd /d "%~dp0.."
where py >nul 2>nul && (py -3 Tools\refresh_animation.py %*) || (python Tools\refresh_animation.py %*)
pause
