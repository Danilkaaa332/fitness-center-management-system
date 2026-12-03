if ([Environment]::OSVersion.Platform -eq [PlatformID]::Win32NT) {
    [Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
    $OutputEncoding = [Console]::OutputEncoding
}

function Read-Setting([string]$Name) {
    $fromProcess = [Environment]::GetEnvironmentVariable($Name)
    if (-not [string]::IsNullOrWhiteSpace($fromProcess)) { return $fromProcess }
    if (-not (Test-Path -LiteralPath $EnvFile -PathType Leaf)) { return $null }
    $value = $null
    foreach ($line in [IO.File]::ReadAllLines($EnvFile)) {
        if ($line -match ('^\s*' + [regex]::Escape($Name) + '\s*=(.*)$')) {
            $value = $Matches[1].Trim()
            if ($value.Length -ge 2 -and ($value[0] -eq "'" -or $value[0] -eq '"') -and $value[0] -eq $value[$value.Length-1]) {
                $value = $value.Substring(1,$value.Length-2)
            }
        }
    }
    return $value
}

function Port-Number($Value, [int]$Default) {
    if ([string]::IsNullOrWhiteSpace([string]$Value)) { return $Default }
    $n = 0
    if (-not [int]::TryParse([string]$Value,[ref]$n) -or $n -lt 1 -or $n -gt 65535) { throw "Некорректный номер порта: $Value" }
    return $n
}

function Test-Port([int]$Port) {
    $socket = [Net.Sockets.TcpClient]::new()
    try { $pending = $socket.ConnectAsync('127.0.0.1',$Port); return ($pending.Wait(500) -and $socket.Connected) }
    catch { return $false } finally { $socket.Dispose() }
}

function Docker-Value([string[]]$Arguments) {
    # Вывод диагностики Docker не смешивается со значениями (в том числе с локальным секретом).
    $ErrorActionPreference = 'Continue'
    $result = @(& docker @Arguments 2>$null)
    if ($LASTEXITCODE -eq 0) { return ($result -join "`n").Trim() }
    return $null
}

function Run-Docker([string[]]$Arguments) {
    & docker @Arguments
    if ($LASTEXITCODE -ne 0) { throw "Команда Docker завершилась ошибкой. Проверьте сообщения выше." }
}

function Start-Engine {
    if (-not (Get-Command docker -ErrorAction SilentlyContinue)) { throw "Установите Docker Desktop с Linux-контейнерами и откройте его." }
    $engine = Docker-Value @('info','--format','{{.OSType}}')
    if (-not $engine) {
        $desktop = Join-Path $env:ProgramFiles 'Docker\Docker\Docker Desktop.exe'
        if (Test-Path -LiteralPath $desktop) { Start-Process -FilePath $desktop }
        Write-Host 'Ожидание запуска Docker Desktop...'
        for ($i=0; $i -lt 60 -and -not $engine; $i++) {
            Start-Sleep 2
            $engine = Docker-Value @('info','--format','{{.OSType}}')
        }
    }
    if ($engine -ne 'linux') { throw 'Запустите Docker Desktop в режиме Linux-контейнеров.' }
    if (-not (Docker-Value @('compose','version','--short'))) { throw 'Требуется Docker Compose v2 из Docker Desktop.' }
}


function Project-Name {
    $state = [IO.Directory]::CreateDirectory((Join-Path $Root '.fitnessclub-portable'))
    $identity = Join-Path $state.FullName 'project-name'
    if (Test-Path -LiteralPath $identity) {
        $saved = [IO.File]::ReadAllText($identity).Trim()
        if ($saved -notmatch '^fitnessclub-copy(?:-[0-9a-f]{16})?$') { throw 'Некорректный локальный идентификатор проекта.' }
        return $saved
    }
    # Adopt existing containers only when they belong to this exact installation.
    $rootPath = [IO.Path]::GetFullPath($Root).TrimEnd('\','/')
    $projects = @()
    $ids = Docker-Value @('ps','-aq','--filter','label=com.docker.compose.service=copy-db')
    if ($null -eq $ids) { throw 'Не удалось проверить существующие установки Docker.' }
    foreach ($id in ($ids -split "`n")) {
        if (-not $id) { continue }
        $raw = Docker-Value @('inspect','--format','{{json .Config.Labels}}',$id)
        if (-not $raw) { continue }
        $labels = $raw | ConvertFrom-Json
        $directory = [string]$labels.'com.docker.compose.project.working_dir'
        $project = [string]$labels.'com.docker.compose.project'
        if ($directory.TrimEnd('\','/') -ieq $rootPath -and $project -match '^fitnessclub-copy(?:-[0-9a-f]{16})?$') { $projects += $project }
    }
    $projects = @($projects | Select-Object -Unique)
    if ($projects.Count -gt 1) { throw 'В этой папке найдено несколько старых проектов Docker. Выберите нужную базу через Create-Copy.cmd.' }
    $name = if ($projects.Count -eq 1) { $projects[0] } else { 'fitnessclub-copy-' + [Guid]::NewGuid().ToString('N').Substring(0,16) }
    [IO.File]::WriteAllText($identity,$name)
    return $name
}

function Get-SourceStamp {
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        $inputs = @(Get-ChildItem -LiteralPath $Root -Directory | Where-Object { $_.Name -like 'FitnessClub.*' -and $_.Name -ne 'FitnessClub.Tests' } | ForEach-Object {
            Get-ChildItem -LiteralPath $_.FullName -Recurse -File | Where-Object {
                $_.FullName -notmatch '[\\/](bin|obj)[\\/]' -and $_.Extension -in @('.cs','.csproj','.sql','.xaml')
            }
        })
        $inputs += Get-Item -LiteralPath (Join-Path $Root 'Desktop.Dockerfile')
        [string[]]$hashes = @(foreach ($f in $inputs) { $f.FullName.Substring($Root.Length).Replace('\','/') + ':' + (Get-FileHash -LiteralPath $f.FullName -Algorithm SHA256).Hash })
        [Array]::Sort($hashes,[StringComparer]::Ordinal)
        return [BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes(($hashes -join "`n")))).Replace('-','')
    } finally { $sha.Dispose() }
}

function Get-WindowsPrograms([switch]$Rebuild) {
    $generated = Join-Path $Root '.fitnessclub-portable/programs'
    $stampFile = Join-Path $generated 'source.sha256'
    $stamp = Get-SourceStamp
    foreach ($candidate in @($generated,$Root)) {
        $client = Join-Path $candidate 'Windows-Client/FitnessClub.Desktop.exe'
        $server = Join-Path $candidate 'Windows-Server/FitnessClub.Api.exe'
        $versionFile = if ($candidate -eq $generated) { $stampFile } else { Join-Path $Root 'Windows-Client/source.sha256' }
        if (-not $Rebuild -and (Test-Path -LiteralPath $client) -and (Test-Path -LiteralPath $server) -and (Test-Path -LiteralPath $versionFile) -and [IO.File]::ReadAllText($versionFile).Trim() -eq $stamp) {
            return [pscustomobject]@{Client=$client; Server=$server; Directory=$candidate}
        }
    }
    Write-Host 'Docker собирает программы для Windows. При первом запуске это может занять несколько минут.'
    [void][IO.Directory]::CreateDirectory($generated)
    & docker build --target launchers --output 'type=local,dest=.fitnessclub-portable/programs' -f Desktop.Dockerfile . | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'Сборка программ для Windows не удалась.' }
    [IO.File]::WriteAllText($stampFile,$stamp)
    return [pscustomobject]@{Client=(Join-Path $generated 'Windows-Client/FitnessClub.Desktop.exe'); Server=(Join-Path $generated 'Windows-Server/FitnessClub.Api.exe'); Directory=$generated}
}
