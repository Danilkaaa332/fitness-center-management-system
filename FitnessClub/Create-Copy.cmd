@echo off
setlocal
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\Create-Copy.ps1" %*
set "club_result=%ERRORLEVEL%"
pause
exit /b %club_result%
