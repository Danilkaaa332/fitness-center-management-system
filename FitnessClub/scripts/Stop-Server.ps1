$ErrorActionPreference = 'Stop'
$Root = Split-Path -Parent $PSScriptRoot
. (Join-Path $PSScriptRoot 'HostTools.ps1')
Push-Location -LiteralPath $Root
$lock = $null
try {
    $state = [IO.Directory]::CreateDirectory((Join-Path $Root '.fitnessclub-portable'))
    try { $lock = [IO.File]::Open((Join-Path $state.FullName 'start.lock'),'OpenOrCreate','ReadWrite','None') }
    catch { throw 'Запуск или остановка уже выполняются.' }

    # Закрываем только WPF-клиент, PID и полный путь которого сохранены этой копией.
    $pidPath = Join-Path $state.FullName 'client.pid'
    $clientPathFile = Join-Path $state.FullName 'client.path'
    if ((Test-Path -LiteralPath $pidPath) -and (Test-Path -LiteralPath $clientPathFile)) {
        $clientPid = 0
        $expectedClient = [IO.Path]::GetFullPath([IO.File]::ReadAllText($clientPathFile).Trim())
        if ([int]::TryParse([IO.File]::ReadAllText($pidPath).Trim(),[ref]$clientPid) -and $clientPid -gt 0) {
            $clientProcess = Get-Process -Id $clientPid -ErrorAction SilentlyContinue
            if ($clientProcess) {
                $runningClient = $null
                try { $runningClient = [IO.Path]::GetFullPath($clientProcess.MainModule.FileName) } catch { }
                if ($runningClient -and $runningClient -ieq $expectedClient) {
                    if ($clientProcess.CloseMainWindow()) {
                        if (-not $clientProcess.WaitForExit(5000)) { $clientProcess.Kill(); $clientProcess.WaitForExit() }
                    } else { $clientProcess.Kill(); $clientProcess.WaitForExit() }
                    Write-Host 'Окно FitnessClub закрыто.'
                } else {
                    Write-Warning 'PID уже принадлежит другому процессу; посторонний процесс не остановлен.'
                }
            }
        }
        Remove-Item -LiteralPath $pidPath,$clientPathFile -Force -ErrorAction SilentlyContinue
    }

    Run-Docker @('compose','-p',(Project-Name),'-f','compose.yaml','stop')
    Write-Host 'Автономная копия остановлена. Данные сохранены.'
} catch { [Console]::Error.WriteLine($_.Exception.Message); exit 1 }
finally { if ($lock) { $lock.Dispose() }; Pop-Location }
exit 0
