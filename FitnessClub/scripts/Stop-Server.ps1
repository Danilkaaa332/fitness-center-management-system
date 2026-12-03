$ErrorActionPreference = 'Stop'
$Root = Split-Path -Parent $PSScriptRoot
. (Join-Path $PSScriptRoot 'HostTools.ps1')
Push-Location -LiteralPath $Root
$lock = $null
try {
    $state = [IO.Directory]::CreateDirectory((Join-Path $Root '.fitnessclub-portable'))
    try { $lock = [IO.File]::Open((Join-Path $state.FullName 'start.lock'),'OpenOrCreate','ReadWrite','None') }
    catch { throw 'Запуск или остановка уже выполняются.' }
    Run-Docker @('compose','-p',(Project-Name),'-f','compose.yaml','stop')
    Write-Host 'Автономная копия остановлена. Данные сохранены.'
} catch { [Console]::Error.WriteLine($_.Exception.Message); exit 1 }
finally { if ($lock) { $lock.Dispose() }; Pop-Location }
exit 0
