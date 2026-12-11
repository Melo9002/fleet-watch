#Requires -Version 5.1
<#
.SYNOPSIS
Manages the FleetWatch Windows Service and retains previous releases.
.DESCRIPTION
Install and Update require trusted Windows publish output. Install requires an
external JSON configuration and a pre-provisioned data directory. The default
service identity is LocalService. Grant its filesystem access before installing.
Uninstall only removes the service registration and leaves all files intact.
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [Parameter(Mandatory)]
    [ValidateSet('Install', 'Update', 'Start', 'Stop', 'Status', 'Uninstall')]
    [string]$Action,
    [string]$PublishDirectory,
    [string]$ConfigPath,
    [string]$InstallRoot,
    [pscredential]$ServiceCredential,
    [switch]$StartAfterInstall,
    [switch]$AllowRemoteBinding
)

$ErrorActionPreference = 'Stop'
$serviceName = 'FleetWatch'
$binaryName = 'FleetWatch.Web.exe'
$defaultUrls = 'http://localhost:5078'

function Get-LocalPath([string]$Path) {
    if ($Path -notmatch '^[A-Za-z]:[\\/]' -or $Path -match '[\x00-\x1f"]' -or $Path.Substring(2).Contains(':')) {
        throw 'Expected an absolute drive path. UNC paths and alternate data streams are unsupported.'
    }

    $full = [IO.Path]::GetFullPath($Path).TrimEnd('\', '/')
    if ($full.Length -le 2) { throw 'A drive root is not a valid FleetWatch path.' }
    $drive = [IO.DriveInfo]::new([IO.Path]::GetPathRoot($full))
    if ($drive.DriveType -eq [IO.DriveType]::Network) { throw 'Network-mapped paths are unsupported.' }
    return $full
}

function Test-UnderPath([string]$Path, [string]$Root) {
    return $Path.StartsWith($Root.TrimEnd('\', '/') + '\', [StringComparison]::OrdinalIgnoreCase)
}

function Assert-NoReparsePoint([string]$Path) {
    $current = $Path
    while ($current) {
        $item = Get-Item -LiteralPath $current -Force -ErrorAction SilentlyContinue
        if ($item -and ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "Reparse points are unsupported in FleetWatch deployment paths: $current"
        }
        $parent = [IO.Path]::GetDirectoryName($current)
        if ($parent -eq $current) { break }
        $current = $parent
    }
}

function Read-DeploymentConfig([string]$Path, [string]$Root, [bool]$RemoteAllowed) {
    $file = Get-Item -LiteralPath $Path
    if ($file.PSIsContainer -or $file.Extension -ine '.json' -or $file.Length -gt 1048576) {
        throw 'Deployment configuration must be a JSON file of at most 1 MiB.'
    }
    if (Test-UnderPath $Path $Root) { throw 'Keep deployment configuration outside the installation root.' }
    Assert-NoReparsePoint $Path

    try {
        $document = Get-Content -LiteralPath $Path -Raw -Encoding UTF8 | ConvertFrom-Json -ErrorAction Stop
    }
    catch {
        throw 'Unable to load the external deployment JSON. Check its syntax and read permissions.'
    }
    $data = Get-LocalPath ([string]$document.FleetWatch.DataDirectory)
    if ($data -eq $Root -or (Test-UnderPath $data $Root) -or (Test-UnderPath $Root $data)) {
        throw 'FleetWatch:DataDirectory and the installation root must be separate.'
    }

    Assert-NoReparsePoint $data
    if (-not (Test-Path -LiteralPath $data -PathType Container)) {
        throw 'Pre-create FleetWatch:DataDirectory and grant the selected service identity its required access.'
    }

    $urls = if ($document.Urls) { [string]$document.Urls } else { $defaultUrls }
    $endpoints = @($urls.Split(';', [StringSplitOptions]::RemoveEmptyEntries))
    if ($document.Kestrel.Endpoints) {
        $endpoints += @($document.Kestrel.Endpoints.PSObject.Properties | ForEach-Object { [string]$_.Value.Url })
    }
    if ($endpoints.Count -eq 0 -or $urls -match '["\x00-\x1f]') { throw 'No valid service URL was configured.' }
    foreach ($endpoint in $endpoints) {
        $uri = $null
        if (-not [uri]::TryCreate($endpoint.Trim(), [UriKind]::Absolute, [ref]$uri) -or
            $uri.Scheme -notin @('http', 'https') -or $uri.UserInfo -or
            $uri.AbsolutePath -ne '/' -or $uri.Query -or $uri.Fragment) {
            throw 'Use absolute HTTP or HTTPS binding URLs without credentials, path, query, or fragment.'
        }
        $ip = $null
        $local = $uri.Host -ieq 'localhost' -or
            ([Net.IPAddress]::TryParse($uri.Host.Trim('[', ']'), [ref]$ip) -and [Net.IPAddress]::IsLoopback($ip))
        if (-not $local -and (-not $RemoteAllowed -or $uri.Scheme -ne 'https')) {
            throw 'A non-loopback binding requires HTTPS and explicit -AllowRemoteBinding.'
        }
    }

    return [pscustomobject]@{ DataDirectory = $data; Urls = $urls }
}

function Get-PublishEntries([string]$Directory) {
    Assert-NoReparsePoint $Directory
    foreach ($name in @($binaryName, 'FleetWatch.Web.dll', 'FleetWatch.Web.deps.json', 'FleetWatch.Web.runtimeconfig.json')) {
        if (-not (Test-Path -LiteralPath (Join-Path $Directory $name) -PathType Leaf)) {
            throw 'Use complete Windows dotnet publish output as -PublishDirectory.'
        }
    }

    $remaining = [Collections.Generic.Queue[string]]::new()
    $remaining.Enqueue($Directory)
    while ($remaining.Count -gt 0) {
        $folder = $remaining.Dequeue()
        foreach ($entry in Get-ChildItem -LiteralPath $folder -Force) {
            if ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) {
                throw 'Publish output must not contain links or junctions.'
            }
            if ($entry.Name -match '^(deployment|data|branding|logs|exports|\.git|\.env(\..*)?|appsettings.*\.json)$' -or
                $entry.Name -match '\.(csv|db[^.]*|sqlite[^.]*|pfx|p12|pem|key|log)$') {
                throw 'Publish output contains deployment, inventory, secret, or runtime data. Use a clean publish directory.'
            }
            if ($entry.PSIsContainer) { $remaining.Enqueue($entry.FullName) }
            $entry
        }
    }
}

function New-Release([string]$Directory, [string]$Releases, [object[]]$Entries) {
    Assert-NoReparsePoint $Releases
    $version = '{0}-{1}' -f [DateTime]::UtcNow.ToString('yyyyMMddHHmmss'), [guid]::NewGuid().ToString('N')
    $incoming = Join-Path $Releases ".incoming-$version"
    $destination = Join-Path $Releases $version
    [void][IO.Directory]::CreateDirectory($incoming)
    foreach ($entry in $Entries) {
        $relative = $entry.FullName.Substring($Directory.Length + 1)
        $copy = Join-Path $incoming $relative
        if (-not (Test-UnderPath $copy $incoming)) { throw 'Publish entry escaped the release path.' }
        Assert-NoReparsePoint $entry.FullName
        if ($entry.PSIsContainer) {
            [void][IO.Directory]::CreateDirectory($copy)
        }
        else {
            [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($copy))
            [IO.File]::Copy($entry.FullName, $copy)
        }
    }

    [IO.Directory]::Move($incoming, $destination)
    return (Join-Path $destination $binaryName)
}

function Get-ServiceCommandLine([string]$Binary, [string]$Configuration, [string]$Urls) {
    return '"{0}" --deployment-config "{1}" --urls "{2}"' -f $Binary, $Configuration, $Urls
}

function Get-OwnedServicePaths($Service, [string]$Releases) {
    if (-not $Service -or $Service.Name -ne $serviceName -or
        $Service.PathName -notmatch '^"(?<binary>[^"]+)" --deployment-config "(?<config>[^"]+)" --urls "(?<urls>[^"]+)"$') {
        throw 'The installed service does not match a FleetWatch registration from this script.'
    }

    $binary = Get-LocalPath $Matches.binary
    $configuration = Get-LocalPath $Matches.config
    $folder = [IO.Path]::GetDirectoryName($binary)
    if ([IO.Path]::GetFileName($binary) -ine $binaryName -or
        [IO.Path]::GetDirectoryName($folder) -ine $Releases -or
        [IO.Path]::GetFileName($folder) -notmatch '^\d{14}-[0-9a-f]{32}$') {
        throw 'The FleetWatch service points outside the expected release layout.'
    }

    Assert-NoReparsePoint $binary
    $serviceUrls = [regex]::Match($Service.PathName, ' --urls "(?<urls>[^"]+)"$').Groups['urls'].Value
    return [pscustomobject]@{ Binary = $binary; Configuration = $configuration; Urls = $serviceUrls }
}

function Set-FleetWatchState([System.ServiceProcess.ServiceControllerStatus]$Expected) {
    $controller = Get-Service -Name $serviceName
    try {
        if ($controller.Status -eq $Expected) { return }
        if ($Expected -eq [System.ServiceProcess.ServiceControllerStatus]::Running) { $controller.Start() }
        else { $controller.Stop() }
        $controller.WaitForStatus($Expected, [TimeSpan]::FromSeconds(35))
        $controller.Refresh()
        if ($controller.Status -ne $Expected) { throw "FleetWatch did not remain in service state $Expected." }
    }
    finally {
        $controller.Dispose()
    }
}

function Set-FleetWatchCommandLine($Service, [string]$CommandLine) {
    $result = Invoke-CimMethod -InputObject $Service -MethodName Change -Arguments @{ PathName = $CommandLine }
    if ($result.ReturnValue -ne 0) { throw "Windows service configuration change failed ($($result.ReturnValue))." }
}

function Update-FleetWatchRelease($Service, [string]$CommandLine, [string]$PreviousBinary) {
    $wasRunning = $Service.State -eq 'Running'
    $switched = $false
    try {
        if ($wasRunning) { Set-FleetWatchState Stopped }
        Set-FleetWatchCommandLine $Service $CommandLine
        $switched = $true
        if ($wasRunning) { Set-FleetWatchState Running }
    }
    catch {
        $updateError = $_
        try {
            if ($switched) {
                Set-FleetWatchState Stopped
                Set-FleetWatchCommandLine $Service $Service.PathName
            }
            if ($wasRunning) { Set-FleetWatchState Running }
        }
        catch {
            throw "FleetWatch update and service rollback failed. Previous release: $PreviousBinary. Rollback error: $($_.Exception.Message)"
        }
        throw $updateError
    }
}

if ([Environment]::OSVersion.Platform -ne [PlatformID]::Win32NT) { throw 'This script manages Windows Services only.' }
$programFiles = [Environment]::GetFolderPath([Environment+SpecialFolder]::ProgramFiles)
$root = if ($InstallRoot) { Get-LocalPath $InstallRoot } else { Join-Path $programFiles 'FleetWatch' }
if (-not (Test-UnderPath $root $programFiles) -or [IO.Path]::GetFileName($root) -ine 'FleetWatch') {
    throw 'The installation root must be a dedicated FleetWatch directory under Program Files.'
}
Assert-NoReparsePoint $root
$releases = Join-Path $root 'releases'
Assert-NoReparsePoint $releases

if ($Action -eq 'Status') {
    $service = Get-CimInstance -ClassName Win32_Service -Filter "Name = '$serviceName'"
    if (-not $service) { Write-Output 'FleetWatch is not registered.'; return }
    $paths = Get-OwnedServicePaths $service $releases
    [pscustomobject]@{ Name = $service.Name; State = $service.State; Identity = $service.StartName
        Executable = $paths.Binary; Configuration = $paths.Configuration }
    return
}

if (-not $PSCmdlet.ShouldProcess("$serviceName (local Windows service)", $Action)) { return }
$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
try {
    $principal = [Security.Principal.WindowsPrincipal]::new($identity)
    if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        throw 'Run the FleetWatch service script from an elevated Windows PowerShell session.'
    }
}
finally {
    $identity.Dispose()
}

$lock = [Threading.Mutex]::new($false, 'Global\FleetWatch.ServiceDeployment')
$locked = $false
try {
    try { $locked = $lock.WaitOne([TimeSpan]::FromSeconds(10)) }
    catch [Threading.AbandonedMutexException] { $locked = $true }
    if (-not $locked) { throw 'Another FleetWatch deployment is in progress.' }

    $service = Get-CimInstance -ClassName Win32_Service -Filter "Name = '$serviceName'"
    if ($Action -eq 'Install') {
        if ($service) { throw 'FleetWatch is already registered. Use Update for a new release.' }
        $configuration = Get-LocalPath $ConfigPath
    }
    else {
        $paths = Get-OwnedServicePaths $service $releases
        $configuration = $paths.Configuration
        if ($ConfigPath -and (Get-LocalPath $ConfigPath) -ine $configuration) {
            throw 'The supplied configuration path differs from the registered path.'
        }
    }

    switch ($Action) {
        'Stop' { Set-FleetWatchState Stopped; return }
        'Start' {
            $deployment = Read-DeploymentConfig $configuration $root $AllowRemoteBinding.IsPresent
            if ($deployment.Urls -ne $paths.Urls) {
                throw 'The configured URLs have changed. Use Update to apply the binding change.'
            }
            Set-FleetWatchState Running
            return
        }
        'Uninstall' {
            Set-FleetWatchState Stopped
            $result = Invoke-CimMethod -InputObject $service -MethodName Delete
            if ($result.ReturnValue -ne 0) { throw "Windows refused service removal ($($result.ReturnValue))." }
            Write-Output 'FleetWatch registration removal requested. Releases, configuration, and data were retained.'
            return
        }
    }

    $source = Get-LocalPath $PublishDirectory
    if ($source -eq $root -or (Test-UnderPath $source $root) -or (Test-UnderPath $root $source)) {
        throw 'Publish into a separate directory before installing or updating FleetWatch.'
    }
    $deployment = Read-DeploymentConfig $configuration $root $AllowRemoteBinding.IsPresent
    if ($configuration -eq $source -or (Test-UnderPath $configuration $source) -or
        $deployment.DataDirectory -eq $source -or (Test-UnderPath $deployment.DataDirectory $source) -or
        (Test-UnderPath $source $deployment.DataDirectory)) {
        throw 'Keep deployment configuration and runtime data outside publish output.'
    }
    $entries = @(Get-PublishEntries $source)
    if ($Action -eq 'Update' -and $service.State -notin @('Running', 'Stopped')) {
        throw 'Wait for FleetWatch to reach Running or Stopped before updating.'
    }
    $binary = New-Release $source $releases $entries
    $commandLine = Get-ServiceCommandLine $binary $configuration $deployment.Urls

    if ($Action -eq 'Install') {
        if (-not $ServiceCredential) {
            $ServiceCredential = [pscredential]::new('NT AUTHORITY\LocalService', [Security.SecureString]::new())
        }
        $serviceParameters = @{
            Name = $serviceName; BinaryPathName = $commandLine; Credential = $ServiceCredential
            StartupType = 'Automatic'; DisplayName = 'FleetWatch'; Description = 'FleetWatch infrastructure monitoring'
        }
        New-Service @serviceParameters | Out-Null
        if ($StartAfterInstall) { Set-FleetWatchState Running }
        Write-Output "Installed FleetWatch release: $binary"
        return
    }

    Update-FleetWatchRelease $service $commandLine $paths.Binary
    Write-Output "Updated FleetWatch release: $binary. Previous release retained at: $($paths.Binary)"
}
finally {
    if ($locked) { $lock.ReleaseMutex() }
    $lock.Dispose()
}
