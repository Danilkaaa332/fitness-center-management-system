@echo off
setlocal
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\Stop-Server.ps1" %*
set "club_result=%ERRORLEVEL%"
if not "%club_result%"=="0" pause
exit /b %club_result%
