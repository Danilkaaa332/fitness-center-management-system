[CmdletBinding()]
param([switch]$NoClient,[switch]$RebuildApps)
$ErrorActionPreference = 'Stop'
$Root = Split-Path -Parent $PSScriptRoot
. (Join-Path $PSScriptRoot 'HostTools.ps1')
Push-Location -LiteralPath $Root
$lock = $null
try {
    $state = [IO.Directory]::CreateDirectory((Join-Path $Root '.fitnessclub-portable'))
    try { $lock = [IO.File]::Open((Join-Path $state.FullName 'start.lock'),'OpenOrCreate','ReadWrite','None') }
    catch { throw 'Из этой папки уже выполняется запуск или остановка.' }
    Start-Engine
    $compose = @('compose','-p',(Project-Name),'-f','compose.yaml')
    if (-not $NoClient -or $RebuildApps) { $programs = Get-WindowsPrograms -Rebuild:$RebuildApps }
    Run-Docker ($compose + @('up','-d','--wait','copy-db'))
    $dbAuth = Docker-Value ($compose + @('exec','-T','copy-db','sh','-c','PGPASSWORD=$(cat /run/fitness/postgres) psql -h 127.0.0.1 -X -w -U fitnessclub -d fitnessclub -At -c ''select 1'''))
    if ($dbAuth -ne '1') { throw 'Пароль в томе credentials не соответствует PostgreSQL. Не удаляйте том с данными. Восстановите прежний файл пароля или экспортируйте базу через Create-Copy.cmd.' }
    Run-Docker ($compose + @('up','-d','--build','copy-api'))
    $address = Docker-Value ($compose + @('port','copy-api','8080'))
    if ($address -notmatch '^127\.0\.0\.1:(\d+)$') { throw 'Docker не сообщил локальный порт API. Проверьте docker compose ps.' }
    $url = 'http://127.0.0.1:' + $Matches[1] + '/'
    $ready = $false
    for ($i=0; $i -lt 60 -and -not $ready; $i++) {
        try {
            $health = Invoke-RestMethod ($url+'health') -TimeoutSec 3 -ErrorAction Stop
            $ready = ($health.status -eq 'ok' -and $health.database -eq 'PostgreSQL')
        } catch { }
        if (-not $ready) { Start-Sleep 2 }
    }
    if (-not $ready) {
        & docker @compose logs --tail 25 copy-api
        throw 'Локальная база не готова. Проверьте каталог data и сообщения API выше.'
    }
    $counts = Docker-Value ($compose + @('exec','-T','copy-db','psql','-X','-w','-U','fitnessclub','-d','fitnessclub','-At','-c','select (select count(*) from customers),(select count(*) from memberships),(select count(*) from visits),(select count(*) from workouts)'))
    if ($counts -match '^(\d+)\|(\d+)\|(\d+)\|(\d+)$') { Write-Host "Локальная база готова. Клиентов $($Matches[1]), абонементов $($Matches[2]), посещений $($Matches[3]), тренировок $($Matches[4])." -ForegroundColor Green }
    $dbAddress = Docker-Value ($compose + @('port','copy-db','5432'))
    Write-Host "PostgreSQL для pgAdmin: $dbAddress / fitnessclub"
    Write-Host "API на этом компьютере: $url"
    if (-not $NoClient) {
        $env:FITNESS_LOCAL_API_URL = $url
        $env:FITNESS_API_URL = $url
        foreach ($name in @('FITNESS_CONNECTION_FILE','PGPASSWORD','POSTGRES_PASSWORD','FITNESS_ADMIN_PASSWORD','ConnectionStrings__FitnessClub')) { Remove-Item "Env:\$name" -ErrorAction SilentlyContinue }
        $setupToken = Docker-Value ($compose + @('exec','-T','copy-api','cat','/run/fitness/admin'))
        if ($setupToken -notmatch '^[0-9a-f]{48}$') { throw 'Не удалось получить временный секрет первоначальной настройки.' }
        try {
            $env:FITNESS_ADMIN_SETUP_TOKEN = $setupToken
            $clientProcess = Start-Process -FilePath $programs.Client -WorkingDirectory (Split-Path $programs.Client) -PassThru
            [IO.File]::WriteAllText((Join-Path $state.FullName 'client.pid'), [string]$clientProcess.Id)
            [IO.File]::WriteAllText((Join-Path $state.FullName 'client.path'), [IO.Path]::GetFullPath($programs.Client))
        } finally {
            Remove-Item Env:\FITNESS_ADMIN_SETUP_TOKEN -ErrorAction SilentlyContinue
            $setupToken = $null
        }
    }
} catch { [Console]::Error.WriteLine($_.Exception.Message); exit 1 }
finally { if ($lock) { $lock.Dispose() }; Pop-Location }
exit 0
