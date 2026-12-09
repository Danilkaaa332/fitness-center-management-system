[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$Root = Split-Path -Parent $PSScriptRoot
Push-Location $Root
$compose = @('compose','-p','fitnessclub-test','-f','compose.test.yaml')
$trxPath = Join-Path $Root 'TestResults/fitnessclub-tests.trx'
try {
    if (-not (Get-Command docker -ErrorAction SilentlyContinue)) { throw 'Для интеграционных тестов установите Docker Desktop и запустите его.' }
    if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { throw 'Установите .NET SDK 9.0 для сборки и запуска тестов.' }
    & docker info *> $null
    if ($LASTEXITCODE -ne 0) { throw 'Docker Desktop не запущен. Запустите Docker Desktop и повторите Test.cmd.' }
    $sdk = (& dotnet --version).Trim()
    if ($LASTEXITCODE -ne 0 -or $sdk -notmatch '^9\.') { throw 'Для проекта требуется .NET SDK 9.x.' }
    & docker @compose up -d --wait
    if ($LASTEXITCODE -ne 0) { throw 'Не удалось запустить отдельную тестовую PostgreSQL на 127.0.0.1:55432.' }

    $env:FITNESS_TEST_POSTGRES = 'Host=127.0.0.1;Port=55432;Database=fitnessclub_test;Username=fitnessclub_test;Password=fitnessclub_test_password;Pooling=false'
    dotnet restore FitnessClub.sln
    if ($LASTEXITCODE -ne 0) { throw 'dotnet restore завершился с ошибкой.' }
    dotnet build FitnessClub.sln -c Release --no-restore
    if ($LASTEXITCODE -ne 0) { throw 'dotnet build завершился с ошибкой.' }

    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $trxPath) | Out-Null
    if (Test-Path -LiteralPath $trxPath) { Remove-Item -LiteralPath $trxPath -Force }
    dotnet test FitnessClub.sln -c Release --no-build --logger 'trx;LogFileName=fitnessclub-tests.trx' --results-directory (Split-Path -Parent $trxPath)
    $testExit = $LASTEXITCODE

    if (Test-Path -LiteralPath $trxPath) {
        [xml]$result = [IO.File]::ReadAllText($trxPath)
        $counters = $result.GetElementsByTagName('Counters') | Select-Object -First 1
        if ($counters) {
            $passed = [int]$counters.GetAttribute('passed')
            $failed = [int]$counters.GetAttribute('failed')
            $skipped = [int]$counters.GetAttribute('notExecuted')
            $total = [int]$counters.GetAttribute('total')
            Write-Host ("Результат тестов: всего {0}; успешно {1}; ошибок {2}; не выполнено/пропущено {3}." -f $total,$passed,$failed,$skipped)
        }
        Write-Host ('Подробный отчёт: ' + $trxPath)
    } else {
        Write-Warning 'TRX-отчёт не создан. Проверьте вывод dotnet test.'
    }
    if ($testExit -ne 0) { throw 'Один или несколько тестов завершились с ошибкой. См. TRX-отчёт.' }
    Write-Host 'Сборка и все обязательные модульные и PostgreSQL-интеграционные тесты завершились успешно.' -ForegroundColor Green
} catch {
    [Console]::Error.WriteLine($_.Exception.Message)
    exit 1
} finally {
    Remove-Item Env:\FITNESS_TEST_POSTGRES -ErrorAction SilentlyContinue
    if (Get-Command docker -ErrorAction SilentlyContinue) {
        & docker @compose down --volumes --remove-orphans 2>$null
    }
    Pop-Location
}
