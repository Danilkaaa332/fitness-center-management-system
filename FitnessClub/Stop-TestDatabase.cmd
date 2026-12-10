@echo off
setlocal
cd /d "%~dp0"
echo Stopping isolated PostgreSQL test database...
docker compose -p fitnessclub-test -f compose.test.yaml down --volumes --remove-orphans
if errorlevel 1 (
    echo Could not stop the test database. Check Docker Desktop.
    pause
    exit /b 1
)
echo Test database stopped. The working application database was not changed.
pause
exit /b 0
