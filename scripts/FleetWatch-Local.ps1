#Requires -Version 5.1
[CmdletBinding()]
param(
    [ValidateSet('Menu', 'Start', 'Stop', 'Open', 'Status', 'Login', 'CopyPassword', 'KeepAwake', 'HoldAwake',
        'SetCredentials', 'TransferSnmp', 'RequestSnmpTransfer', 'ExportSnmpTransfer', 'ImportSnmpTransfer')]
    [string]$Action = 'Menu',
    [string]$ProfileDirectory,
    [string]$TransferDirectory,
    [switch]$NoBrowser
)

$ErrorActionPreference = 'Stop'
$defaultProfile = !$ProfileDirectory
if (!$ProfileDirectory) { $ProfileDirectory = Join-Path (Split-Path $PSScriptRoot) 'data\local' }
$directory = [IO.Path]::GetFullPath($ProfileDirectory)
# A network launch runs on the caller's PC and can lock the host PC's SQLite files.
$driveRoot = [IO.Path]::GetPathRoot($directory)
if ($driveRoot.StartsWith('\\') -or [IO.DriveInfo]::new($driveRoot).DriveType -eq [IO.DriveType]::Network) {
    throw 'Open FleetWatch.cmd on the host PC from a local folder / Abra FleetWatch.cmd no PC de destino em uma pasta local.'
}
$config = Join-Path $directory 'deployment.local.json'
$binary = Join-Path $directory 'app\FleetWatch.Web.exe'
$state = Join-Path $directory 'process.json'
$url = 'http://127.0.0.1:5078'

$portable = $defaultProfile -and (Test-Path -LiteralPath (Join-Path $directory 'portable.flag') -PathType Leaf)

function Get-OwnedProcess {
    if (!(Test-Path -LiteralPath $state -PathType Leaf)) { return }
    $record = Get-Content -LiteralPath $state -Raw | ConvertFrom-Json
    $process = Get-Process -Id ([int]$record.ProcessId) -ErrorAction SilentlyContinue
    if ($process -and $process.Path -ieq $binary -and
        $process.StartTime.ToUniversalTime().Ticks -eq [long]$record.StartedAt) {
        $process
    }
}

function Test-Panel {
    try {
        $response = Invoke-RestMethod "$url/health/live" -TimeoutSec 2
        return $response.status -ceq 'running'
    }
    catch { return $false }
}

function Request-Awake([System.Diagnostics.Process]$Process) {
    $lease = [Threading.Mutex]::new($false, 'Local\FleetWatch.LocalLauncher.Awake')
    $entered = $false
    try {
        try { $entered = $lease.WaitOne(0) }
        catch [Threading.AbandonedMutexException] { $entered = $true }
        if (!$entered) { return }
        Add-Type -Namespace FleetWatch -Name NativePower -MemberDefinition @'
        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        public static extern uint SetThreadExecutionState(uint flags);
'@
        $keepAwake = [uint32]2147483649
        $continuous = [uint32]2147483648
        if ([FleetWatch.NativePower]::SetThreadExecutionState($keepAwake) -eq 0) {
            throw 'Windows refused the temporary sleep request.'
        }
        try { $Process.WaitForExit() }
        finally { [void][FleetWatch.NativePower]::SetThreadExecutionState($continuous) }
    }
    finally {
        if ($entered) { $lease.ReleaseMutex() }
        $lease.Dispose()
    }
}

function Read-LocalSecret([string]$FileName) {
    $path = Join-Path $directory $FileName
    if (!(Test-Path -LiteralPath $path -PathType Leaf)) {
        throw "Missing $FileName. Use option 8 / Use a opcao 8 para cadastrar a credencial."
    }
    $protected = (Get-Content -LiteralPath $path -Raw).Trim()
    try {
        ConvertTo-SecureString -String $protected -ErrorAction Stop
    }
    catch {
        throw "Windows could not open $FileName for this user. Use option 8 to enter it on this PC / Use a opcao 8 para cadastrar a credencial neste PC."
    }
}

function Get-LocalSnmpCommunity {
    $unreadable = $false
    $community = $env:FLEETWATCH_SNMP_COMMUNITY
    if (![string]::IsNullOrWhiteSpace($community) -and $community.Length -le 256) { return $community }

    if (Test-Path -LiteralPath (Join-Path $directory 'snmp.secret') -PathType Leaf) {
        try {
            $secret = Read-LocalSecret 'snmp.secret'
            try { $community = [pscredential]::new('snmp', $secret).GetNetworkCredential().Password }
            finally { $secret.Dispose() }
            if (![string]::IsNullOrWhiteSpace($community) -and $community.Length -le 256) { return $community }
        }
        catch {
            $unreadable = $true
        }
    }

    $portableFile = Join-Path $directory 'snmp.local.json'
    if (Test-Path -LiteralPath $portableFile -PathType Leaf) {
        try {
            $settings = Get-Content -LiteralPath $portableFile -Raw -Encoding UTF8 | ConvertFrom-Json -ErrorAction Stop
            $value = $settings.community
            if ($settings -is [pscustomobject] -and $value -is [string] -and
                ![string]::IsNullOrWhiteSpace($value) -and $value.Length -le 256 -and $value -notmatch '[\x00-\x1f]') {
                Write-Host 'SNMP: portable configuration loaded / configuracao portatil carregada.' -ForegroundColor Green
                return $value
            }
        }
        catch { } # JSON errors may include the secret. Only show the safe message below.
        Write-Warning 'Invalid snmp.local.json. Check the community field / Confira o campo community em snmp.local.json.'
    }

    if ($unreadable) { Write-Warning 'Windows could not read snmp.secret for this account / O Windows nao abriu snmp.secret nesta conta.' }
    Write-Warning 'No SNMP read community found. The dashboard will open without new toner or imaging drum readings.'
    Write-Warning 'Check the old monitor''s Community setting or ask printer support for the read-only SNMP community. Save it with option 8, then stop and start FleetWatch.'
    Write-Warning 'Comunidade SNMP de leitura ausente. O painel abrira sem novas leituras de toner ou unidade de imagem.'
    Write-Warning 'Confira a configuracao Community do monitor antigo ou peca a comunidade de leitura ao suporte de impressoras. Salve pela opcao 8 e reinicie o FleetWatch.'
}

function Write-LocalSecret([string]$FileName, [Security.SecureString]$Value) {
    $path = Join-Path $directory $FileName
    $pending = Join-Path $directory ('.credential-' + [guid]::NewGuid().ToString('N'))
    try {
        [IO.File]::WriteAllText($pending, (ConvertFrom-SecureString -SecureString $Value))
        if ([IO.File]::Exists($path)) {
            $backup = $pending + '.previous'
            [IO.File]::Replace($pending, $path, $backup)
            [IO.File]::Delete($backup)
        }
        else {
            [IO.File]::Move($pending, $path)
        }
    }
    finally {
        if ([IO.File]::Exists($pending)) { [IO.File]::Delete($pending) }
    }
    Write-Host "Saved on this PC / Salvo neste PC: $FileName"
}

function Set-LocalSecret([string]$FileName, [string]$Prompt) {
    $value = Read-Host -Prompt $Prompt -AsSecureString
    try {
        if ($value.Length -gt 0) { Write-LocalSecret $FileName $value }
    }
    finally {
        $value.Dispose()
    }
}

function Invoke-SnmpTransfer([string]$Step) {
    $folder = if ($TransferDirectory) {
        [IO.Path]::GetFullPath($TransferDirectory)
    }
    else {
        Join-Path $directory 'snmp-transfer'
    }
    [void][IO.Directory]::CreateDirectory($folder)
    Write-Host "Transfer folder / Pasta de transferencia: $folder"
    $request = Join-Path $folder 'fleetwatch-snmp-request.cer'
    $package = Join-Path $folder 'fleetwatch-snmp-transfer.cms'

    if ($Step -eq 'RequestSnmpTransfer') {
        if ((Test-Path -LiteralPath $request) -or (Test-Path -LiteralPath $package)) {
            throw 'Move the previous request and package out of the transfer folder first / Mova a solicitacao e o pacote anteriores para fora da pasta.'
        }
        $subject = 'CN=FleetWatch SNMP transfer ' + [guid]::NewGuid().ToString('N')
        $cert = New-SelfSignedCertificate -Type DocumentEncryptionCert -Subject $subject -CertStoreLocation 'Cert:\CurrentUser\My' -KeyExportPolicy NonExportable -NotAfter (Get-Date).AddDays(1)
        try {
            Export-Certificate -Cert $cert -FilePath $request -NoClobber | Out-Null
        }
        catch {
            Remove-Item -LiteralPath "Cert:\CurrentUser\My\$($cert.Thumbprint)" -DeleteKey
            throw
        }
        Write-Host 'Copy fleetwatch-snmp-request.cer to the transfer folder on the old PC, then choose 9, then 2.'
        Write-Host 'Copie fleetwatch-snmp-request.cer para a pasta de transferencia no PC antigo. Escolha 9, depois 2.'
        Write-Host (Get-FileHash -LiteralPath $request -Algorithm SHA256).Hash
        return
    }

    if (!(Test-Path -LiteralPath $request -PathType Leaf)) {
        throw 'Place fleetwatch-snmp-request.cer in the transfer folder / Coloque fleetwatch-snmp-request.cer na pasta de transferencia.'
    }
    $requestFile = Get-Item -LiteralPath $request
    if ($requestFile.PSIsContainer -or $requestFile.Length -gt 16384 -or
        [Security.Cryptography.X509Certificates.X509Certificate2]::GetCertContentType($request) -ne 'Cert') {
        throw 'Invalid transfer request / Solicitacao de transferencia invalida.'
    }
    $cert = [Security.Cryptography.X509Certificates.X509Certificate2]::new($request)
    try {
        if ($cert.Subject -notmatch '^CN=FleetWatch SNMP transfer [0-9a-f]{32}$' -or $cert.NotAfter -lt (Get-Date)) {
            throw 'The request is invalid or expired / Solicitacao invalida ou vencida.'
        }

        if ($Step -eq 'ExportSnmpTransfer') {
            if (Test-Path -LiteralPath $package) { throw 'A transfer package already exists / Ja existe um pacote de transferencia.' }
            $certificateBytes = [IO.MemoryStream]::new($cert.RawData)
            try { Write-Host (Get-FileHash -InputStream $certificateBytes -Algorithm SHA256).Hash }
            finally { $certificateBytes.Dispose() }
            $confirmation = Read-Host 'If the fingerprint matches the new PC, type YES / Se o codigo confere no PC novo, digite SIM'
            if ($confirmation -notin 'YES', 'SIM') { return }
            $secret = Read-LocalSecret 'snmp.secret'
            try {
                $plaintext = [pscredential]::new('snmp', $secret).GetNetworkCredential().Password
                $encrypted = Protect-CmsMessage -To $cert -Content $plaintext
                $output = [IO.File]::Open($package, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write)
                try {
                    $bytes = [Text.Encoding]::ASCII.GetBytes($encrypted)
                    $output.Write($bytes, 0, $bytes.Length)
                }
                finally { $output.Dispose() }
            }
            finally {
                $plaintext = $null
                $secret.Dispose()
            }
            Write-Host 'Copy fleetwatch-snmp-transfer.cms to the transfer folder on the new PC, then choose 9, then 3.'
            Write-Host 'Copie fleetwatch-snmp-transfer.cms para a pasta de transferencia no PC novo. Escolha 9, depois 3.'
            return
        }

        if (!(Test-Path -LiteralPath $config -PathType Leaf)) {
            throw 'Set up deployment.local.json first / Configure deployment.local.json primeiro.'
        }
        $keyPath = "Cert:\CurrentUser\My\$($cert.Thumbprint)"
        $privateCert = Get-Item -LiteralPath $keyPath -ErrorAction SilentlyContinue
        if (!$privateCert -or !$privateCert.HasPrivateKey) {
            throw 'Import on the Windows account that made the request / Importe na conta do Windows que criou a solicitacao.'
        }
        if (!(Test-Path -LiteralPath $package -PathType Leaf)) {
            throw 'Place fleetwatch-snmp-transfer.cms in the transfer folder / Coloque fleetwatch-snmp-transfer.cms na pasta de transferencia.'
        }
        $packet = Get-Item -LiteralPath $package
        if ($packet.PSIsContainer -or $packet.Length -gt 65536) { throw 'Invalid transfer package / Pacote de transferencia invalido.' }
        $plaintext = Unprotect-CmsMessage -LiteralPath $package -To $privateCert
        if ([string]::IsNullOrWhiteSpace($plaintext) -or $plaintext.Length -gt 1024 -or $plaintext -match '[\x00-\x1f]') {
            throw 'Invalid SNMP community in the package / Comunidade SNMP invalida no pacote.'
        }
        $secret = ConvertTo-SecureString -String $plaintext -AsPlainText -Force
        try { Write-LocalSecret 'snmp.secret' $secret }
        finally {
            $plaintext = $null
            $secret.Dispose()
        }
        Remove-Item -LiteralPath $keyPath -DeleteKey
        Write-Host 'Start FleetWatch, or restart if it is running / Inicie ou reinicie o FleetWatch.'
    }
    finally {
        $cert.Dispose()
    }
}

function Get-StartupFailure {
    $errorFile = Join-Path $directory 'fleetwatch-error.log'
    $tail = Get-Content -LiteralPath $errorFile -Tail 80 -ErrorAction SilentlyContinue
    switch -Regex ($tail) {
        'install or update .NET|hostfxr|framework.*not found' { return 'Missing .NET runtime. Copy the complete portable app / Falta o .NET. Copie a pasta app portatil completa.' }
        'UnauthorizedAccessException|Access.*denied|acesso negado|readonly database' { return 'Access denied. Use a writable local folder / Acesso negado. Use uma pasta local com permissao de escrita.' }
        'database is locked|being used by another process' { return 'Database in use. Run Stop-FleetWatch.cmd / Banco em uso. Execute Stop-FleetWatch.cmd.' }
        'JsonException|invalid JSON|Failed to load configuration' { return 'Check deployment.local.json syntax / Verifique o formato de deployment.local.json.' }
        'SqliteException' { return 'Cannot open inventory. Check the database copy / Falha ao abrir o inventario. Confira a copia do banco.' }
    }
    if (!$process.HasExited) { return 'Still starting or health check failed. Try option 4 / Inicializando ou sem resposta. Tente a opcao 4.' }
    return "Startup failed / Falha ao iniciar ($($process.ExitCode)). $errorFile"
}

function Invoke-Action([string]$Choice) {
    $process = Get-OwnedProcess
    switch ($Choice) {
        'TransferSnmp' {
            Write-Host '1. New PC: create request / PC novo: criar solicitacao'
            Write-Host '2. Old PC: encrypt saved SNMP community / PC antigo: criptografar comunidade SNMP'
            Write-Host '3. New PC: import package / PC novo: importar pacote'
            switch (Read-Host 'Transfer step / Etapa') {
                '1' { Invoke-SnmpTransfer 'RequestSnmpTransfer' }
                '2' { Invoke-SnmpTransfer 'ExportSnmpTransfer' }
                '3' { Invoke-SnmpTransfer 'ImportSnmpTransfer' }
            }
        }
        { $_ -in 'RequestSnmpTransfer', 'ExportSnmpTransfer', 'ImportSnmpTransfer' } {
            Invoke-SnmpTransfer $Choice
        }
        'Status' {
            if ($process -and (Test-Panel)) { Write-Host "Running / Em execucao: $url" }
            elseif ($process) { Write-Host 'Process running, panel unavailable / Painel indisponivel.' }
            else { Write-Host 'Stopped / Parado.' }
        }
        'Open' {
            if (!$process -or !(Test-Panel)) { throw 'Start FleetWatch first / Inicie o FleetWatch primeiro.' }
            if (!$NoBrowser) { Start-Process $url }
        }
        'Stop' {
            if ($process) {
                Stop-Process -InputObject $process
                if (!$process.WaitForExit(10000)) { throw 'FleetWatch did not exit / FleetWatch nao encerrou.' }
            }
            Write-Host 'Stopped / Parado.'
        }
        { $_ -in 'Login', 'CopyPassword' } {
            $credential = [pscredential]::new('operator', (Read-LocalSecret 'login.secret'))
            Write-Host ('Username / Usuario: ' + $credential.UserName)
            $password = $credential.GetNetworkCredential().Password
            if ($Choice -eq 'CopyPassword') {
                Set-Clipboard -Value $password
                if ((Get-Clipboard -Raw) -cne $password) {
                    throw 'Could not verify the clipboard. Use option 5 / Use a opcao 5 para ver a senha.'
                }
                Write-Host 'Password copied. Paste it into the login form / Senha copiada. Cole no campo de senha.'
            }
            else {
                Write-Host ('Password / Senha: ' + $password)
            }
        }
        'SetCredentials' {
            if (!(Test-Path -LiteralPath $config -PathType Leaf)) {
                throw 'Set up deployment.local.json first / Configure deployment.local.json primeiro.'
            }
            Write-Host 'Enter the printer read community, not your Windows password. Input is hidden. Enter skips.'
            Write-Host 'Digite a comunidade de leitura da impressora, nao a senha do Windows. Entrada oculta. Enter pula.'
            Write-Host 'No community? Use 9 to transfer from the working PC / Sem a comunidade? Use 9 para transferir do PC que funciona.'
            Set-LocalSecret 'snmp.secret' 'SNMP read community / Comunidade SNMP de leitura'
            if ($process) { Write-Host 'Restart FleetWatch to apply SNMP changes / Reinicie o FleetWatch para aplicar alteracoes de SNMP.' }
        }
        'KeepAwake' {
            if (!$process) { throw 'Start FleetWatch first / Inicie o FleetWatch primeiro.' }
            $arguments = '-NoProfile -File "{0}" -Action HoldAwake -ProfileDirectory "{1}"' -f $PSCommandPath, $directory
            Start-Process powershell.exe -ArgumentList $arguments -WindowStyle Hidden
            Write-Host 'Requested sleep prevention until FleetWatch stops / Solicitado manter o PC acordado ate parar.'
        }
        'Start' {
            if (!$process) {
                if (!(Test-Path -LiteralPath $config -PathType Leaf) -or !(Test-Path -LiteralPath $binary -PathType Leaf)) {
                    throw 'Publish FleetWatch and configure the local profile / Publique e configure o perfil local.'
                }
                if (@(Get-NetTCPConnection -LocalPort 5078 -State Listen -ErrorAction SilentlyContinue).Count -gt 0) {
                    throw 'Port 5078 is busy / Porta 5078 em uso.'
                }
                $previous = $env:FLEETWATCH_SNMP_COMMUNITY
                try {
                    $demo = $false
                    if ($portable) {
                        foreach ($file in 'coreclr.dll','hostfxr.dll','e_sqlite3.dll') {
                            if (!(Test-Path -LiteralPath (Join-Path (Split-Path $binary) $file) -PathType Leaf)) {
                                throw "Incomplete copy / Copia incompleta: $file"
                            }
                        }
                        try { $demo = (Get-Content -LiteralPath $config -Raw -Encoding UTF8 | ConvertFrom-Json).FleetWatch.DemoMode -eq $true }
                        catch { throw 'Invalid deployment.local.json / deployment.local.json invalido.' }
                    }
                    if (!$demo) { $env:FLEETWATCH_SNMP_COMMUNITY = Get-LocalSnmpCommunity }
                    $arguments = '--deployment-config "{0}" --urls "{1}" --FleetWatch:LocalDashboard=true' -f $config, $url
                    # A copied local database travels with the launcher. Preserve custom external profiles.
                    if ($defaultProfile -and ($portable -or ((Test-Path -LiteralPath (Join-Path $directory 'inventory.db') -PathType Leaf) -or
                        (Test-Path -LiteralPath (Join-Path $directory 'demo.db') -PathType Leaf)))) {
                        $arguments += ' --FleetWatch:DataDirectory "{0}"' -f $directory
                    }
                    $launch = @{
                        FilePath = $binary
                        WorkingDirectory = Split-Path $binary
                        ArgumentList = $arguments
                        WindowStyle = 'Hidden'
                        RedirectStandardOutput = Join-Path $directory 'fleetwatch.log'
                        RedirectStandardError = Join-Path $directory 'fleetwatch-error.log'
                        PassThru = $true
                    }
                    $process = Start-Process @launch
                    @{ ProcessId = $process.Id; StartedAt = [string]$process.StartTime.ToUniversalTime().Ticks } |
                        ConvertTo-Json | Set-Content -LiteralPath $state -Encoding UTF8
                }
                finally { $env:FLEETWATCH_SNMP_COMMUNITY = $previous }
            }
            $deadline = [DateTime]::UtcNow.AddSeconds(20)
            do {
                if ($process.HasExited) { break }
                if (Test-Panel) {
                    Write-Host "Running / Em execucao: $url"
                    if (!$NoBrowser) { Start-Process $url }
                    return
                }
                Start-Sleep -Milliseconds 300
            } while ([DateTime]::UtcNow -lt $deadline)
            throw (Get-StartupFailure)
        }
    }
}

function Invoke-Locked([string]$Choice) {
    if ($Choice -notin 'Start', 'Stop') {
        Invoke-Action $Choice
        return
    }

    $mutex = [Threading.Mutex]::new($false, 'Local\FleetWatch.LocalLauncher.5078')
    $entered = $false
    try {
        try { $entered = $mutex.WaitOne([TimeSpan]::FromSeconds(30)) }
        catch [Threading.AbandonedMutexException] { $entered = $true }
        if (!$entered) { throw 'Another FleetWatch command is running / Outro comando esta em andamento.' }
        Invoke-Action $Choice
    }
    finally {
        if ($entered) { $mutex.ReleaseMutex() }
        $mutex.Dispose()
    }
}

if ($Action -eq 'HoldAwake') {
    $process = Get-OwnedProcess
    if ($process) { Request-Awake $process }
    exit
}

if ($Action -ne 'Menu') {
    Invoke-Locked $Action
    exit
}

if ($portable) {
    Write-Host 'FleetWatch Portable'
    try { Invoke-Locked 'Start' }
    catch { Write-Host $_.Exception.Message -ForegroundColor Red }
}

do {
    Write-Host ''
    Write-Host 'FleetWatch'
    Write-Host '1. Start and open / Iniciar e abrir'
    Write-Host '2. Stop / Parar'
    Write-Host '3. Open panel / Abrir painel'
    Write-Host '4. Status'
    Write-Host '6. Keep PC awake / Manter PC acordado'
    Write-Host '8. Set credentials on this PC / Cadastrar credenciais neste PC'
    Write-Host '9. Transfer SNMP between PCs / Transferir SNMP entre computadores'
    Write-Host '0. Exit / Sair'
    $choice = Read-Host 'Option / Opcao'
    $choices = @{
        '1' = 'Start'; '2' = 'Stop'; '3' = 'Open'; '4' = 'Status'
        '6' = 'KeepAwake'; '8' = 'SetCredentials'; '9' = 'TransferSnmp'
    }
    if ($choices.ContainsKey($choice)) {
        try { Invoke-Locked $choices[$choice] }
        catch { Write-Host $_.Exception.Message -ForegroundColor Red }
    }
} while ($choice -ne '0')
