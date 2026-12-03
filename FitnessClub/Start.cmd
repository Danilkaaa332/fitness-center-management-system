@echo off
setlocal
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\Start-Server.ps1" %*
set "club_result=%ERRORLEVEL%"
pause
exit /b %club_result%
