#Requires -Version 5.1
# Tests use only local temporary fixture files. SCM commands are not executed.
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$scriptPath = Join-Path $PSScriptRoot 'FleetWatch-Service.ps1'
$parseErrors = $null
$ast = [System.Management.Automation.Language.Parser]::ParseFile($scriptPath, [ref]$null, [ref]$parseErrors)
if ($parseErrors) { throw ($parseErrors | Out-String) }
if ([Environment]::OSVersion.Platform -ne [PlatformID]::Win32NT) {
    Write-Output 'FleetWatch service script parses successfully. Windows filesystem tests were skipped.'
    return
}

foreach ($definition in $ast.EndBlock.Statements) {
    if ($definition -is [System.Management.Automation.Language.FunctionDefinitionAst]) {
        . ([scriptblock]::Create($definition.Extent.Text))
    }
}

$serviceName = 'FleetWatch'
$binaryName = 'FleetWatch.Web.exe'
$defaultUrls = 'http://localhost:5078'

function Assert-Equal($Expected, $Actual) {
    if ($Expected -cne $Actual) { throw "Expected '$Expected' but got '$Actual'." }
}

function Assert-Fails([scriptblock]$Operation, [string]$Pattern) {
    try { & $Operation | Out-Null }
    catch {
        if ($_.Exception.Message -match $Pattern) { return }
        throw
    }
    throw "Expected a failure matching '$Pattern'."
}

function Set-TestConfig([string]$Path, [string]$Data, [string]$Urls) {
    $config = @{ FleetWatch = @{ DataDirectory = $Data } }
    if ($Urls) { $config.Urls = $Urls }
    [IO.File]::WriteAllText($Path, ($config | ConvertTo-Json -Depth 5 -Compress))
}

$tempParent = (Get-Item -LiteralPath ([IO.Path]::GetTempPath())).FullName.TrimEnd('\', '/')
$temp = Join-Path $tempParent ('fleetwatch-service-test-' + [Guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($temp)
try {
    $installation = Join-Path $temp 'FleetWatch'
    $releases = Join-Path $installation 'releases'
    $data = Join-Path $temp 'FleetWatch Data'
    $package = Join-Path $temp 'Published Files'
    $configuration = Join-Path $temp 'deployment settings.json'
    [void][IO.Directory]::CreateDirectory($data)
    [void][IO.Directory]::CreateDirectory($package)

    Assert-Fails { Get-LocalPath 'relative\input' } 'absolute drive path'
    Assert-Fails { Get-LocalPath '\\example.invalid\share' } 'absolute drive path'
    Assert-Fails { Get-LocalPath ($configuration + ':other') } 'alternate data streams'
    Assert-Equal $configuration (Get-LocalPath $configuration)
    $localService = [pscredential]::new('NT AUTHORITY\LocalService', [Security.SecureString]::new())
    Assert-Equal 'NT AUTHORITY\LocalService' $localService.UserName

    Set-TestConfig $configuration $data ''
    $checked = Read-DeploymentConfig $configuration $installation $false
    Assert-Equal $defaultUrls $checked.Urls
    Assert-Equal $data $checked.DataDirectory

    Set-TestConfig $configuration $data 'http://fleet.example.invalid:5078'
    Assert-Fails { Read-DeploymentConfig $configuration $installation $true } 'requires HTTPS'
    Set-TestConfig $configuration $data 'https://fleet.example.invalid:5443'
    Assert-Fails { Read-DeploymentConfig $configuration $installation $false } 'explicit'
    Assert-Equal 'https://fleet.example.invalid:5443' (Read-DeploymentConfig $configuration $installation $true).Urls
    Set-TestConfig $configuration $data 'https://viewer@fleet.example.invalid:5443/'
    Assert-Fails { Read-DeploymentConfig $configuration $installation $true } 'without credentials'
    Set-TestConfig $configuration (Join-Path $installation 'UnsafeData') ''
    Assert-Fails { Read-DeploymentConfig $configuration $installation $false } 'must be separate'
    [IO.File]::WriteAllText($configuration, '{"synthetic-private-marker":')
    Assert-Fails { Read-DeploymentConfig $configuration $installation $false } 'Unable to load the external deployment JSON'

    Assert-Fails { Get-PublishEntries $package } 'complete Windows dotnet publish'
    foreach ($name in @($binaryName, 'FleetWatch.Web.dll', 'FleetWatch.Web.deps.json', 'FleetWatch.Web.runtimeconfig.json')) {
        [IO.File]::WriteAllText((Join-Path $package $name), 'synthetic package fixture')
    }
    $unsafePackageFile = Join-Path $package 'runtime.db'
    [IO.File]::WriteAllText($unsafePackageFile, 'synthetic runtime fixture')
    Assert-Fails { Get-PublishEntries $package } 'runtime data'
    [IO.File]::Delete($unsafePackageFile)
    $entries = @(Get-PublishEntries $package)
    Assert-Equal 4 $entries.Count
    $first = New-Release $package $releases $entries
    $second = New-Release $package $releases $entries
    if ($first -eq $second -or -not [IO.File]::Exists($first) -or -not [IO.File]::Exists($second)) {
        throw 'Distinct versioned releases were not retained.'
    }

    $firstCommand = Get-ServiceCommandLine $first $configuration $defaultUrls
    $secondCommand = Get-ServiceCommandLine $second $configuration $defaultUrls
    $existing = [pscustomobject]@{ Name = $serviceName; State = 'Running'; PathName = $firstCommand }
    $registered = Get-OwnedServicePaths $existing $releases
    Assert-Equal $first $registered.Binary
    Assert-Equal $configuration $registered.Configuration
    Assert-Equal $defaultUrls $registered.Urls
    $other = [pscustomobject]@{ Name = $serviceName; PathName = Get-ServiceCommandLine (Join-Path $temp $binaryName) $configuration $defaultUrls }
    Assert-Fails { Get-OwnedServicePaths $other $releases } 'outside the expected release'

    # Replace SCM-facing functions in this fixture only.
    $calls = [Collections.Generic.List[string]]::new()
    $runtime = [pscustomobject]@{ Path = $firstCommand; FailStart = $false }
    function Set-FleetWatchState([string]$Expected) {
        $calls.Add($Expected)
        if ($Expected -eq 'Running' -and $runtime.FailStart -and $runtime.Path -eq $secondCommand) {
            throw 'Synthetic start failure'
        }
    }
    function Set-FleetWatchCommandLine($Service, [string]$CommandLine) {
        if ($Service.Name -ne $serviceName) { throw 'Wrong service scope.' }
        $runtime.Path = $CommandLine
        $calls.Add($(if ($CommandLine -eq $firstCommand) { 'old' } else { 'new' }))
    }
    function Get-CimInstance { throw 'An offline test attempted to access the Service Control Manager.' }

    Update-FleetWatchRelease $existing $secondCommand $first
    Assert-Equal 'Stopped,new,Running' ($calls -join ',')
    $calls.Clear()
    $runtime.Path = $firstCommand
    $runtime.FailStart = $true
    Assert-Fails { Update-FleetWatchRelease $existing $secondCommand $first } 'Synthetic start failure'
    Assert-Equal 'Stopped,new,Running,Stopped,old,Running' ($calls -join ',')
    Assert-Equal $firstCommand $runtime.Path
    & $scriptPath -Action Uninstall -WhatIf

    Write-Output 'FleetWatch service script syntax, path, binding, publish, rollback, and no-mutation tests passed.'
}
finally {
    $resolved = (Get-Item -LiteralPath $temp).FullName
    if ((Split-Path -Parent $resolved) -eq $tempParent -and (Split-Path -Leaf $resolved) -like 'fleetwatch-service-test-*') {
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
