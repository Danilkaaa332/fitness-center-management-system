[CmdletBinding()]
param([string]$Container,[int]$DatabasePort,[string]$DatabaseHost,[string]$DatabaseName,[string]$DatabaseUser,[switch]$ForRepository)
$ErrorActionPreference = 'Stop'
$Root = Split-Path -Parent $PSScriptRoot
$EnvFile = Join-Path $Root '.env'
. (Join-Path $PSScriptRoot 'HostTools.ps1')

function Read-DbSecret {
    $secret = Read-Host "Действующий пароль PostgreSQL для $($source.User) на вашем ПК" -AsSecureString
    try { return [Net.NetworkCredential]::new('', $secret).Password } finally { $secret.Dispose() }
}

function Native-Probe($s) {
    $ErrorActionPreference = 'Continue'
    $env:POSTGRES_HOST = $s.HostName; $env:POSTGRES_PORT = [string]$s.Port
    $env:POSTGRES_DB = $s.Db; $env:POSTGRES_USER = $s.User; $env:POSTGRES_PASSWORD = $s.Password
    $env:FITNESS_LOCAL_DB_AUTH = '1'
    $env:FITNESS_EXPORT_SELECTED = '1'
    Remove-Item Env:\FITNESS_EXPORT_IDENTITY -ErrorAction SilentlyContinue
    $lines = @(& $programs.Server --check-club-db 2>$null)
    if ($LASTEXITCODE -eq 0 -and $lines.Count) {
        try {
            $r = $lines[-1] | ConvertFrom-Json
            if ($r.state -eq 'Ready' -and $r.identity) { $s.Identity = [string]$r.identity; $env:FITNESS_EXPORT_IDENTITY = $s.Identity; return "$($r.customers)|$($r.memberships)|$($r.visits)|$($r.workouts)" }
            if ($r.state -eq 'NoClubTables') { return 'no-tables' }
        } catch { }
    }
    return ''
}

function Container-Counts($s) {
    $env:PGPASSWORD = $s.Password
    $base = Docker-Value @('exec','-e','PGPASSWORD',$s.Id,'psql','-X','-w','-U',$s.User,'-d',$s.Db,'-At','-c','select (select count(*) from customers),(select count(*) from memberships),(select count(*) from visits)')
    if (-not $base) { return '' }
    $hasWorkouts = Docker-Value @('exec','-e','PGPASSWORD',$s.Id,'psql','-X','-w','-U',$s.User,'-d',$s.Db,'-At','-c',"select to_regclass('workouts') is not null")
    $workouts = '0'
    if ($hasWorkouts -eq 't') {
        $workouts = Docker-Value @('exec','-e','PGPASSWORD',$s.Id,'psql','-X','-w','-U',$s.User,'-d',$s.Db,'-At','-c','select count(*) from workouts')
        if (-not $workouts) { return '' }
    }
    return "$base|$workouts"
}

function Counts-Text($counts) {
    if ($counts -match '^(\d+)\|(\d+)\|(\d+)\|(\d+)$') { return "клиентов $($Matches[1]), абонементов $($Matches[2]), посещений $($Matches[3]), тренировок $($Matches[4])" }
    return 'требуется проверка подключения'
}

function Docker-Source($id,$name) {
    $role = Docker-Value @('exec',$id,'printenv','POSTGRES_USER')
    $database = Docker-Value @('exec',$id,'printenv','POSTGRES_DB')
    if (-not $role) { $role='postgres' }; if (-not $database) { $database=$role }
    if ($DatabaseName) { $database=$DatabaseName }; if ($DatabaseUser) { $role=$DatabaseUser }
    $s = [pscustomobject]@{Kind='Docker';Id=$id;Title="Docker $name / $database";Port=0;Db=$database;User=$role;Password='';Counts=''}
    $s.Counts = Container-Counts $s
    if (-not $s.Counts) {
        $s.Password = Docker-Value @('exec',$id,'printenv','POSTGRES_PASSWORD')
        if (-not $s.Password) {
            $secretPath = Docker-Value @('exec',$id,'printenv','POSTGRES_PASSWORD_FILE')
            if ($secretPath -and $secretPath.StartsWith('/')) { $s.Password = Docker-Value @('exec',$id,'cat',$secretPath) }
        }
        if (-not $s.Password) { $s.Password=$originalPassword }
        $s.Counts=Container-Counts $s
    }
    return $s
}

function Save-ContainerCopy($s,$path) {
    $sql = Join-Path $temporary 'read.sql'
    & $programs.Server --write-snapshot-sql $sql
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $sql)) { throw 'Не удалось подготовить запросы для экспорта.' }
    $dir = Docker-Value @('exec',$s.Id,'mktemp','-d','/tmp/fitnessclub-copy.XXXXXXXX')
    if ($dir -notmatch '^/tmp/fitnessclub-copy\.[a-zA-Z0-9]+$') { throw 'Не удалось подготовить временную папку контейнера.' }
    try {
        Run-Docker @('cp',$sql,("$($s.Id):$dir/read.sql"))
        $env:PGPASSWORD = $s.Password
        Run-Docker @('exec','-e','PGPASSWORD','-e','PGCLIENTENCODING=UTF8',$s.Id,'psql','-X','-w','-qAt','-U',$s.User,'-d',$s.Db,'-f',"$dir/read.sql",'-o',"$dir/club.jsonl")
        Run-Docker @('cp',("$($s.Id):$dir/club.jsonl"),$path)
    } finally {
        Remove-Item Env:\PGPASSWORD -ErrorAction SilentlyContinue
        $null = Docker-Value @('exec',$s.Id,'rm','-f',"$dir/read.sql","$dir/club.jsonl")
        $null = Docker-Value @('exec',$s.Id,'rmdir',$dir)
    }
}

function Compose-ForCopy($key,$fileName) {
    $compose = [IO.File]::ReadAllText((Join-Path $Root 'compose.yaml'))
    $pattern = '(?m)^      FITNESS_SNAPSHOT_FILE: /opt/fitness/data/[a-z0-9-]+\.jsonl(?=\r?$)'
    if ([regex]::Matches($compose,$pattern).Count -ne 1) { throw 'Проверьте настройку FITNESS_SNAPSHOT_FILE в compose.yaml.' }
    $compose = [regex]::Replace($compose,'\Aname: fitnessclub-copy(?:-[0-9a-f]{16})?(?=\r?\n)',"name: fitnessclub-copy-$key")
    return [regex]::Replace($compose,$pattern,"      FITNESS_SNAPSHOT_FILE: /opt/fitness/data/$fileName")
}

function New-Delivery($snapshot,$key) {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    Add-Type -AssemblyName System.IO.Compression
    $target = Join-Path $Root "FitnessClub-With-Data-$key.zip"
    $archive = Join-Path $temporary 'delivery.zip'
    $forCopy = Join-Path $temporary 'compose.yaml'
    [IO.File]::WriteAllText($forCopy,(Compose-ForCopy $key 'club.jsonl'),[Text.UTF8Encoding]::new($false))
    $stampFile = Join-Path $temporary 'source.sha256'
    [IO.File]::WriteAllText($stampFile,(Get-SourceStamp))
    # These development settings may contain a private connection string on the owner's PC.
    $clean = @{
        '.env.example' = "POSTGRES_PASSWORD=`nPOSTGRES_PORT=5432`nFITNESS_ADMIN_PASSWORD=`nFITNESS_LOCAL_API_PORT=5080`nFITNESS_DB_HOST_PORT=0`nFITNESS_DB_HOST=db`nFITNESS_DB_PORT=5432`nFITNESS_DB_NAME=fitnessclub`nFITNESS_DB_USER=fitnessclub`nFITNESS_BIND_ADDRESS=0.0.0.0`nFITNESS_SHARED_PORT=5443`n"
        'FitnessClub.Api/appsettings.json' = '{"Logging":{"LogLevel":{"Default":"Information","Microsoft.AspNetCore":"Warning"}},"AllowedHosts":"*"}'
        'FitnessClub.Api/Properties/launchSettings.json' = '{"profiles":{"FitnessClub.Api":{"commandName":"Project","launchBrowser":false,"applicationUrl":"http://localhost:5080","environmentVariables":{"ASPNETCORE_ENVIRONMENT":"Development"}}}}'
    }
    $zip = [IO.Compression.ZipFile]::Open($archive,[IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($rel in [IO.File]::ReadAllLines((Join-Path $Root 'docker/package-files.txt'))) {
            if ($rel -notmatch '^[a-zA-Z0-9_.\-/]+$' -or $rel.StartsWith('/') -or ($rel -split '/') -contains '..') { throw 'Ошибка списка файлов комплекта.' }
            $file = Join-Path $Root $rel
            if ($rel -eq 'compose.yaml') { $file=$forCopy }
            if ($clean.ContainsKey($rel)) {
                $file = Join-Path $temporary ([IO.Path]::GetFileName($rel))
                [IO.File]::WriteAllText($file,$clean[$rel],[Text.UTF8Encoding]::new($false))
            }
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,$file,('FitnessClub/'+$rel),[IO.Compression.CompressionLevel]::Optimal)
        }
        $included = [ordered]@{'data/club.jsonl'=$snapshot; 'Windows-Client/FitnessClub.Desktop.exe'=$programs.Client; 'Windows-Client/source.sha256'=$stampFile; 'Windows-Server/FitnessClub.Api.exe'=$programs.Server}
        foreach ($rel in $included.Keys) {
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,$included[$rel],('FitnessClub/'+$rel),[IO.Compression.CompressionLevel]::Optimal)
        }
    } finally { $zip.Dispose() }
    if ([IO.File]::Exists($target)) { [IO.File]::Replace($archive,$target,[System.Management.Automation.Language.NullString]::Value) }
    else { [IO.File]::Move($archive,$target) }
    return $target
}

Push-Location -LiteralPath $Root
$temporary = $null
try {
    if ($ForRepository) { throw 'Для Git используйте учебный data/example.jsonl. Экспорт личных данных в исходники отключён.' }
    if ($Container -and $DatabasePort) { throw 'Выберите один источник: имя контейнера или порт PostgreSQL.' }
    Start-Engine
    $programs = Get-WindowsPrograms
    $originalPassword = Read-Setting 'POSTGRES_PASSWORD'
    $candidates = @()
    $usedPorts = @()
    if (-not $DatabasePort -and -not $DatabaseHost) {
        $listing = Docker-Value @('ps','--format','{{.ID}}|{{.Names}}|{{.Image}}')
        foreach ($line in ($listing -split "`n")) {
            $fields = $line -split '\|'
            if ($fields.Count -ne 3) { continue }
            if ($fields[1] -match '(?i)(^|[-_])credentials([-_]|$)') { continue }
            if ($Container) { if ($Container -ne $fields[1] -and $Container -ne $fields[0]) { continue } }
            elseif ($fields[1] -notmatch '(?i)fitness|club' -or $fields[2] -notmatch '(?i)postgres|postgis') { continue }
            $s = Docker-Source $fields[0] $fields[1]
            $candidates += $s
            $published = Docker-Value @('port',$s.Id,'5432/tcp')
            if ($s.Counts -and ($published -split "`n")[0] -match ':(\d+)$') { $usedPorts += [int]$Matches[1] }
        }
        $stopped = Docker-Value @('ps','-a','--filter','status=exited','--format','{{.ID}}|{{.Names}}|{{.Image}}')
        foreach ($line in ($stopped -split "`n")) {
            $fields = $line -split '\|'
            if ($fields.Count -ne 3) { continue }
            if ($fields[1] -match '(?i)(^|[-_])credentials([-_]|$)') { continue }
            if ($Container) { if ($Container -ne $fields[1] -and $Container -ne $fields[0]) { continue } }
            elseif ($fields[1] -notmatch '(?i)fitness|club' -or $fields[2] -notmatch '(?i)postgres|postgis') { continue }
            $candidates += [pscustomobject]@{Kind='Stopped';Id=$fields[0];Name=$fields[1];Title=("Docker " + $fields[1] + " (остановлен)");Counts=''}
        }
    }
    if (-not $Container) {
        $hostName = if ($DatabaseHost) { $DatabaseHost } else { Read-Setting 'POSTGRES_HOST' }
        if (-not $hostName -or $hostName -in @('db','copy-db')) { $hostName='localhost' }
        $db = if ($DatabaseName) { $DatabaseName } else { Read-Setting 'POSTGRES_DB' }; if (-not $db) { $db='fitnessclub' }
        $role = if ($DatabaseUser) { $DatabaseUser } else { Read-Setting 'POSTGRES_USER' }; if (-not $role) { $role='fitnessclub' }
        $preferred = Port-Number (Read-Setting 'POSTGRES_PORT') 5432
        $ports = if ($DatabasePort) { @(Port-Number $DatabasePort 5432) } elseif ($hostName -notin @('localhost','127.0.0.1')) { @($preferred) } else { @($preferred,5432,5433) | Select-Object -Unique }
        foreach ($port in $ports) {
            if (-not $DatabasePort -and $port -in $usedPorts -and $hostName -in @('127.0.0.1','localhost')) { continue }
            if (-not $DatabasePort -and $hostName -in @('127.0.0.1','localhost') -and -not (Test-Port $port)) { continue }
            $s = [pscustomobject]@{Kind='Windows';Identity='';HostName=$hostName;Title="PostgreSQL ${hostName}:$port / $db";Port=$port;Db=$db;User=$role;Password=$originalPassword;Counts=''}
            $s.Counts=Native-Probe $s
            if ($s.Counts -ne 'no-tables') { $candidates += $s }
        }
    }
    if (-not $candidates.Count) { throw 'Доступная база клуба не найдена. Запустите прежнюю службу PostgreSQL или её контейнер. При другом порте выполните Create-Copy.cmd -DatabasePort НОМЕР.' }
    if ($candidates.Count -gt 1) {
        Write-Host 'Выберите базу со своими записями.'
        for ($i=0; $i -lt $candidates.Count; $i++) { Write-Host ("{0}. {1} — {2}" -f ($i+1),$candidates[$i].Title,(Counts-Text $candidates[$i].Counts)) }
        $number = 0
        if (-not [int]::TryParse((Read-Host 'Номер'),[ref]$number) -or $number -lt 1 -or $number -gt $candidates.Count) { throw 'Выбор отменён.' }
        $source = $candidates[$number-1]
    } else { $source = $candidates[0] }
    if ($source.Kind -eq 'Stopped') {
        Write-Host ("Запускается прежний контейнер " + $source.Name)
        Run-Docker @('start',$source.Id)
        for ($i=0; $i -lt 30; $i++) {
            $check = Docker-Value @('exec',$source.Id,'pg_isready')
            if ($check -match 'accepting connections') { break }
            Start-Sleep 1
        }
        $source = Docker-Source $source.Id $source.Name
    }
    if ($source.Counts -notmatch '^\d+\|\d+\|\d+\|\d+$') {
        $source.Password = Read-DbSecret
        $source.Counts = if ($source.Kind -eq 'Docker') { Container-Counts $source } else { Native-Probe $source }
        if ($source.Counts -notmatch '^\d+\|\d+\|\d+\|\d+$') { throw 'Таблицы клуба или идентификатор базы не удалось прочитать. Проверьте имя базы, роль и порт. Для старой схемы нужен доступ к pg_control_system(). Архив не создавался.' }
    }
    Write-Host ("Источник: " + $source.Title + ' — ' + (Counts-Text $source.Counts))
    $temporary = Join-Path (Join-Path $Root '.fitnessclub-portable') ('export-' + [Guid]::NewGuid().ToString('N'))
    [void][IO.Directory]::CreateDirectory($temporary)
    $snapshot = Join-Path $temporary 'club.jsonl'
    if ($source.Kind -eq 'Docker') { Save-ContainerCopy $source $snapshot }
    else {
        $selectedIdentity = $source.Identity
        $verified = Native-Probe $source
        if (-not $verified -or -not $selectedIdentity -or $source.Identity -ne $selectedIdentity) { throw 'Выбранная база изменилась; экспорт отменён.' }
        & $programs.Server --export-snapshot $snapshot
        if ($LASTEXITCODE -ne 0) { throw 'Экспорт исходной базы не удался.' }
    }
    $header = Get-Content -LiteralPath $snapshot -Encoding UTF8 -TotalCount 1 | ConvertFrom-Json
    if ($header.schema -eq 1) {
        Write-Warning 'Старая схема: в ней нет сотрудников, тарифов, возвратов, журнала и дат продаж. Эти сведения не могут быть восстановлены из этого источника.'
        if ((Read-Host 'Продолжить экспорт старой базы? Введите ДА') -ne 'ДА') { throw 'Экспорт отменён.' }
    } elseif ($header.schema -eq 2) {
        Write-Warning 'Источник использует схему до учёта тренировок. В снимке будут сохранены клиенты, абонементы, посещения, сотрудники, тарифы, возвраты и журнал, но не тренировки: исходная база их не содержит.'
    }
    $key = (Get-FileHash -LiteralPath $snapshot -Algorithm SHA256).Hash.Substring(0,16).ToLowerInvariant()
    $path = New-Delivery $snapshot $key
    Write-Host "Готово. Передайте этот архив: $path" -ForegroundColor Green
} catch { [Console]::Error.WriteLine($_.Exception.Message); exit 1 }
finally {
    Remove-Item Env:\PGPASSWORD -ErrorAction SilentlyContinue
    if ($temporary -and [IO.Directory]::Exists($temporary)) { [IO.Directory]::Delete($temporary,$true) }
    Pop-Location
}
exit 0
