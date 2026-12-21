#Requires -Version 5.1
param([string]$App = 'data\FleetWatch-Portable\data\local\app')
$ErrorActionPreference = 'Stop'
$root = Join-Path (Split-Path $PSScriptRoot) ('data\portable-build\QA copy ' + [guid]::NewGuid().ToString('N'))
$local = Join-Path $root 'data\local'
[void][IO.Directory]::CreateDirectory($local)
Copy-Item -LiteralPath $App -Destination (Join-Path $local 'app') -Recurse
Copy-Item -LiteralPath 'FleetWatch.cmd','Stop-FleetWatch.cmd' -Destination $root
$exe = Join-Path $local 'app\FleetWatch.Web.exe'
$stop = Join-Path $root 'Stop-FleetWatch.cmd'
$start = Join-Path $root 'FleetWatch.cmd'
$stdout = Join-Path $root 'stdout.log'
$stderr = Join-Path $root 'stderr.log'
$lockPath = Join-Path $local 'inventory.db.lock'
$env:FLEETWATCH_SNMP_COMMUNITY = $null
$env:FleetWatch__Monitoring__EnableLiveCollection = 'false'
$env:DOTNET_ROOT = 'Z:\unavailable'
'win-x64' | Set-Content (Join-Path $local 'portable-v2.flag')
'{"FleetWatch":{"DataDirectory":"INVALID","DemoMode":false,"Monitoring":{"EnableLiveCollection":false}}}' | Set-Content (Join-Path $local 'deployment.local.json') -Encoding UTF8
'{"community":"fixture-only"}' | Set-Content (Join-Path $local 'snmp.local.json') -Encoding UTF8
'unreadable' | Set-Content (Join-Path $local 'snmp.secret')
'broken' | Set-Content (Join-Path $local 'process.json')
function Wait-ForPortableUrl([int]$Count) {
    for ($i=0; $i -lt 100; $i++) {
        $lines = @(Get-Content $stdout | Where-Object { $_ -match '^FleetWatch: http://127\.0\.0\.1:\d+$' })
        if ($lines.Count -ge $Count) { return $lines[-1].Substring(12) }
        if ($server.HasExited) { break }
        Start-Sleep -Milliseconds 200
    }
    throw "Dashboard failed. See synthetic test output in $root"
}
$handle = [IO.File]::Open($lockPath,'OpenOrCreate','ReadWrite','None')
try {
    $probe = Start-Process -FilePath $exe -ArgumentList '--portable-no-browser' -PassThru -WindowStyle Hidden -RedirectStandardError $stderr
    $null = $probe.Handle
    if (!$probe.WaitForExit(15000)) { throw 'Lock check timed out' }
    $probe.WaitForExit()
    if ($probe.ExitCode -ne 1 -or (Get-Content -Raw $stderr) -notmatch 'FW-LOCK') { throw 'Expected lock contention' }
}
finally { $handle.Dispose() }
foreach ($round in 1..2) {
    $server = Start-Process -FilePath $start -ArgumentList '-NoBrowser' -WorkingDirectory $root -WindowStyle Hidden -PassThru -RedirectStandardOutput $stdout -RedirectStandardError $stderr
    try {
        $url = Wait-ForPortableUrl 1
        if ((Invoke-WebRequest $url -UseBasicParsing -TimeoutSec 10).StatusCode -ne 200) { throw 'No dashboard' }
        $output = Get-Content -Raw $stdout
        if ($output -notmatch 'SNMP configured' -or $output -match 'fixture-only') { throw 'Credential handling failed' }
        $second = & $start -NoBrowser
        if ($LASTEXITCODE -or "$second" -notmatch 'Reopening' -or (Wait-ForPortableUrl 2) -ne $url) { throw 'Second launch failed' }
        if (!(Test-Path (Join-Path $local 'inventory.db'))) { throw 'Database outside local profile' }
        Write-Host "Round $round - dashboard and second launch OK"
    }
    finally {
        & $stop
        if ($LASTEXITCODE -or !$server.WaitForExit(10000)) { throw 'Stop failed' }
    }
    [IO.File]::Open($lockPath,'Open','ReadWrite','None').Dispose()
}
Write-Host 'Portable smoke test passed.'
