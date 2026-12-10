@echo off
setlocal
cd /d "%~dp0"
echo Starting isolated PostgreSQL test database...
docker info >nul 2>&1
if errorlevel 1 (
    echo Docker Desktop is not running or Docker is unavailable.
    echo Start Docker Desktop and run this file again.
    pause
    exit /b 1
)
docker compose -p fitnessclub-test -f compose.test.yaml up -d --wait
if errorlevel 1 (
    echo Could not start test PostgreSQL on 127.0.0.1:55432.
    pause
    exit /b 1
)
echo Test PostgreSQL is ready on 127.0.0.1:55432.
echo In Visual Studio, select FitnessClub.runsettings as the solution-wide runsettings file.
echo Keep this window open or press any key to close it; the database stays running.
pause
exit /b 0
