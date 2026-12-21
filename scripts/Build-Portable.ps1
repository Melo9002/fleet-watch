#Requires -Version 5.1
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot
$target = Join-Path $repo 'data\FleetWatch-Portable'
$profilePath = Join-Path $target 'data\local'
$app = Join-Path $profilePath 'app'
$config = Join-Path $profilePath 'deployment.local.json'
$stage = Join-Path $repo ('data\portable-build\' + [guid]::NewGuid().ToString('N'))
$next = Join-Path $stage 'app'
$old = Join-Path $stage 'previous'
Push-Location $repo
try {
    if ((Test-Path -LiteralPath $app) -and !(Test-Path -LiteralPath $config)) {
        throw 'Restore deployment.local.json before updating / Restaure deployment.local.json antes de atualizar.'
    }
    dotnet publish src/FleetWatch.Web -c Release -r win-x64 --self-contained true --artifacts-path data/portable-build '-p:NuGetLockFilePath=packages.portable.local.json' -o $next
    if ($LASTEXITCODE) { throw 'Publish failed / Falha na publicacao.' }
    foreach ($file in 'FleetWatch.Web.exe','coreclr.dll','hostfxr.dll','e_sqlite3.dll') {
        if (!(Test-Path -LiteralPath (Join-Path $next $file) -PathType Leaf)) { throw "Missing / Ausente: $file" }
    }
    $mutex = [Threading.Mutex]::new($false, 'Local\FleetWatch.LocalLauncher.5078')
    $entered = $false
    try {
        try { $entered = $mutex.WaitOne(5000) }
        catch [Threading.AbandonedMutexException] { $entered = $true }
        if (!$entered -or (Get-Process -Name FleetWatch.Web -ErrorAction SilentlyContinue |
            Where-Object { $_.Path -eq (Join-Path $app 'FleetWatch.Web.exe') })) {
            throw 'Stop the portable app first / Pare a versao portatil primeiro.'
        }
        [void][IO.Directory]::CreateDirectory($profilePath)
        [void][IO.Directory]::CreateDirectory((Join-Path $target 'scripts'))
        if (!(Test-Path -LiteralPath $config)) {
            [IO.File]::Copy((Join-Path $repo 'config\appsettings.example.json'), $config)
        }
        if (Test-Path -LiteralPath $app) { [IO.Directory]::Move($app, $old) }
        try { [IO.Directory]::Move($next, $app) }
        catch {
            if (Test-Path -LiteralPath $old) { [IO.Directory]::Move($old, $app) }
            throw
        }
        Copy-Item -LiteralPath 'scripts\FleetWatch-Local.ps1' -Destination (Join-Path $target 'scripts')
        Copy-Item -LiteralPath 'FleetWatch.cmd','Stop-FleetWatch.cmd' -Destination $target
        [IO.File]::WriteAllText((Join-Path $profilePath 'portable.flag'), 'win-x64')
        [IO.File]::WriteAllText((Join-Path $profilePath 'portable-v2.flag'), 'win-x64')
        Write-Host "Ready / Pronto: $target\FleetWatch.cmd"
    }
    finally {
        if ($entered) { $mutex.ReleaseMutex() }
        $mutex.Dispose()
    }
}
finally { Pop-Location }
