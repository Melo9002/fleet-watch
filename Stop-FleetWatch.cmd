@echo off
setlocal
if not exist "%~dp0data\local\portable-v2.flag" goto legacy
"%~dp0data\local\app\FleetWatch.Web.exe" --portable-stop
set "result=%errorlevel%"
if "%result%"=="10" (
    echo Already stopped / Ja encerrado.
    exit /b 0
)
if not "%result%"=="0" pause
exit /b %result%

:legacy
title FleetWatch Stop v2
echo FleetWatch Stop v2
set "FW_STOP_ROOT=%~dp0"
powershell.exe -NoProfile -Command ^
  "$ErrorActionPreference = 'Stop';" ^
  "try {" ^
  "  $dir = Join-Path $env:FW_STOP_ROOT 'data\local';" ^
  "  if ($dir.StartsWith('\\') -or [IO.DriveInfo]::new([IO.Path]::GetPathRoot($dir)).DriveType -eq [IO.DriveType]::Network) { exit 19 }" ^
  "  $expected = Join-Path $dir 'app\FleetWatch.Web.exe';" ^
  "  $session = (Get-Process -Id $PID).SessionId;" ^
  "  $apps = @(); $other = $false; $hidden = $false;" ^
  "  foreach ($app in @(Get-Process -Name FleetWatch.Web -ErrorAction SilentlyContinue)) {" ^
  "    if ($app.SessionId -ne $session) { $other = $true; continue }" ^
  "    if (!$app.Path) { $hidden = $true; continue }" ^
  "    if ($app.Path.StartsWith('\\') -or [IO.DriveInfo]::new([IO.Path]::GetPathRoot($app.Path)).DriveType -eq [IO.DriveType]::Network) { $network = $true; continue }" ^
  "    if ($app.Path.EndsWith('\data\local\app\FleetWatch.Web.exe', [StringComparison]::OrdinalIgnoreCase) -and" ^
  "       (Test-Path -LiteralPath (Join-Path (Split-Path $app.Path) 'FleetWatch.Web.dll') -PathType Leaf)) { $apps += $app }" ^
  "  }" ^
  "  $here = @($apps | Where-Object { $_.Path -eq $expected });" ^
  "  if ($here.Count) { $apps = $here }" ^
  "  $dirs = @($dir); $stopped = 0; $skipped = $false;" ^
  "  foreach ($app in $apps) {" ^
  "    $exe = $app.Path; if (!$exe -or $app.HasExited) { continue }" ^
  "    Write-Host $exe;" ^
  "    if ($exe -ne $expected -or $apps.Count -gt 1) {" ^
  "      $answer = Read-Host 'Stop this copy? / Parar esta copia? [S/Y/N]';" ^
  "      if ($answer -notin 'S','Y','SIM','YES') { $skipped = $true; continue }" ^
  "    }" ^
  "    if (!$app.HasExited) { $app.Kill() }" ^
  "    if (!$app.WaitForExit(10000)) { exit 12 }" ^
  "    $stopped++; Write-Host 'FleetWatch stopped / FleetWatch encerrado.';" ^
  "    $folder = Split-Path (Split-Path $exe); if ($folder -notin $dirs) { $dirs += $folder }" ^
  "  }" ^
  "  foreach ($folder in $dirs) {" ^
  "    foreach ($file in 'inventory.db.lock','demo.db.lock') {" ^
  "      $path = Join-Path $folder $file;" ^
  "      if (!(Test-Path -LiteralPath $path -PathType Leaf)) { continue }" ^
  "      for ($i = 0; $i -lt 6; $i++) {" ^
  "        try { $handle = [IO.File]::Open($path,'Open','ReadWrite','None'); $handle.Dispose(); break }" ^
  "        catch {" ^
  "          if (($_.Exception.GetBaseException().HResult -band 65535) -notin 32,33) { throw }" ^
  "          if ($i -lt 5) { Start-Sleep -Milliseconds 400; continue }" ^
  "          if ((Get-Service -Name FleetWatch -ErrorAction SilentlyContinue).Status -eq 'Running') { exit 14 }" ^
  "          if ($other) { exit 15 }; if ($hidden) { exit 11 }; exit 13" ^
  "        }" ^
  "      }" ^
  "      Write-Host ($file + ' - lock available / bloqueio livre');" ^
  "    }" ^
  "  }" ^
  "  if ($skipped) { exit 16 }" ^
  "  if (!$stopped -and !(Test-Path -LiteralPath $dir -PathType Container)) { exit 17 }" ^
  "  if (!$stopped -and $network) { exit 19 }; if (!$stopped) { exit 10 }; exit 0" ^
  "} catch {" ^
  "  $errorInfo = $_.Exception.GetBaseException();" ^
  "  if ($errorInfo -is [UnauthorizedAccessException] -or $errorInfo.NativeErrorCode -eq 5) { exit 11 }" ^
  "  Write-Host $errorInfo.GetType().Name $errorInfo.HResult; exit 18" ^
  "}"
set "code=%errorlevel%"
set "msg=PowerShell failed / Falha no PowerShell"
if "%code%"=="0" set "msg=Stopped. Open FleetWatch.cmd / Encerrado. Abra FleetWatch.cmd"
if "%code%"=="10" set "msg=No local instance found. Try FleetWatch.cmd / Nenhuma instancia local. Tente FleetWatch.cmd"
if "%code%"=="11" set "msg=Access denied. Use the account that started FleetWatch / Acesso negado. Use a conta que iniciou o FleetWatch"
if "%code%"=="12" set "msg=Stop timed out. Wait and retry / Aguarde e tente novamente"
if "%code%"=="13" set "msg=Lock still busy. Do not delete files / Bloqueio em uso. Nao apague arquivos"
if "%code%"=="14" set "msg=Lock busy and FleetWatch service running / Bloqueio em uso e servico FleetWatch ativo"
if "%code%"=="15" set "msg=Lock busy and another Windows session running FleetWatch / Bloqueio em uso e FleetWatch ativo em outra sessao"
if "%code%"=="16" set "msg=Skipped a copy / Uma instancia foi ignorada"
if "%code%"=="17" set "msg=Place this file beside FleetWatch.cmd / Coloque este arquivo ao lado de FleetWatch.cmd"
if "%code%"=="18" set "msg=Unexpected Windows error / Erro inesperado do Windows"
if "%code%"=="19" set "msg=Network copy detected. Check Task Manager on the launching PC / Copia de rede. Confira o Gerenciador de Tarefas no PC de origem"
echo [FW-STOP-%code%] %msg%
if "%code%"=="19" goto finish
set "report=%~dp0FleetWatch-stop-result.log"
(> "%report%" echo [FW-STOP-%code%] %msg%) 2>nul
if errorlevel 1 (
    echo Cannot save result / Nao foi possivel salvar o resultado
) else (
    echo Saved / Salvo: FleetWatch-stop-result.log
)
:finish
if /i not "%~1"=="--no-pause" pause
if "%code%"=="10" exit /b 0
exit /b %code%
