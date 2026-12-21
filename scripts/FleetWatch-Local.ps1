#Requires -Version 5.1
[CmdletBinding()]
param(
    [ValidateSet('Menu', 'Start', 'Stop', 'Open', 'Status', 'Login', 'CopyPassword', 'KeepAwake', 'HoldAwake', 'SetCredentials')]
    [string]$Action = 'Menu',
    [string]$ProfileDirectory,
    [switch]$NoBrowser
)

$ErrorActionPreference = 'Stop'
if (!$ProfileDirectory) { $ProfileDirectory = Join-Path (Split-Path $PSScriptRoot) 'data\local' }
$directory = [IO.Path]::GetFullPath($ProfileDirectory)
$config = Join-Path $directory 'deployment.local.json'
$binary = Join-Path $directory 'app\FleetWatch.Web.exe'
$state = Join-Path $directory 'process.json'
$url = 'http://127.0.0.1:5078'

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

function Set-LocalSecret([string]$FileName, [string]$Prompt) {
    $value = Read-Host -Prompt $Prompt -AsSecureString
    try {
        if ($value.Length -eq 0) { return }
        $path = Join-Path $directory $FileName
        $pending = Join-Path $directory ('.credential-' + [guid]::NewGuid().ToString('N'))
        try {
            [IO.File]::WriteAllText($pending, (ConvertFrom-SecureString -SecureString $value))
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
    finally {
        $value.Dispose()
    }
}

function Invoke-Action([string]$Choice) {
    $process = Get-OwnedProcess
    switch ($Choice) {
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
            Write-Host 'Leave a field blank to skip it / Deixe em branco para pular.'
            Set-LocalSecret 'snmp.secret' 'SNMP read community / Comunidade SNMP de leitura'
            Set-LocalSecret 'login.secret' 'Current FleetWatch operator password / Senha atual do operador do FleetWatch'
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
                    $secretPath = Join-Path $directory 'snmp.secret'
                    if (Test-Path -LiteralPath $secretPath -PathType Leaf) {
                        $env:FLEETWATCH_SNMP_COMMUNITY = [pscredential]::new('snmp',
                            (Read-LocalSecret 'snmp.secret')).GetNetworkCredential().Password
                    }
                    $launch = @{
                        FilePath = $binary
                        WorkingDirectory = Split-Path $binary
                        ArgumentList = '--deployment-config "{0}" --urls "{1}"' -f $config, $url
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
            throw 'Panel unavailable. Check fleetwatch-error.log / Consulte fleetwatch-error.log.'
        }
    }
}

function Invoke-Locked([string]$Choice) {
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

do {
    Write-Host ''
    Write-Host 'FleetWatch'
    Write-Host '1. Start and open / Iniciar e abrir'
    Write-Host '2. Stop / Parar'
    Write-Host '3. Open panel / Abrir painel'
    Write-Host '4. Status'
    Write-Host '5. Show local login / Mostrar login local'
    Write-Host '6. Keep PC awake / Manter PC acordado'
    Write-Host '7. Copy password / Copiar senha'
    Write-Host '8. Set credentials on this PC / Cadastrar credenciais neste PC'
    Write-Host '0. Exit / Sair'
    $choice = Read-Host 'Option / Opcao'
    $choices = @{
        '1' = 'Start'; '2' = 'Stop'; '3' = 'Open'; '4' = 'Status'
        '5' = 'Login'; '6' = 'KeepAwake'; '7' = 'CopyPassword'; '8' = 'SetCredentials'
    }
    if ($choices.ContainsKey($choice)) {
        try { Invoke-Locked $choices[$choice] }
        catch { Write-Host $_.Exception.Message -ForegroundColor Red }
    }
} while ($choice -ne '0')
