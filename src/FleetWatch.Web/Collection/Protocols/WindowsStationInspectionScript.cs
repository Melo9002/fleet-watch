using System.Text;

namespace FleetWatch.Web.Collection.Protocols;

public sealed partial class WindowsStationInspector
{
    private static readonly string EncodedInspection = Convert.ToBase64String(Encoding.Unicode.GetBytes("""
        $ErrorActionPreference = 'Stop'
        $ProgressPreference = 'SilentlyContinue'
        $WarningPreference = 'SilentlyContinue'
        [Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)
        $profile = $env:FLEETWATCH_WMI_PROFILE | ConvertFrom-Json
        $timeout = [uint32]$env:FLEETWATCH_WMI_TIMEOUT
        $inspectApps = @($profile.expectedProcesses).Count -gt 0
        $inspectQueue = $null -ne $profile.expectedPrinterQueue

        function CheckValue($state, $reason = $null) {
            @{ state = $state; reason = $reason }
        }

        function ClassifyFailure($record) {
            $category = [string]$record.CategoryInfo.Category
            $identity = [string]$record.FullyQualifiedErrorId
            $cimStatus = [string]$record.Exception.StatusCode
            if ($category -in @('PermissionDenied','SecurityError','AuthenticationError') -or
                $cimStatus -eq 'AccessDenied' -or $identity -match '0x(80070005|8007052E|80041003)') {
                return @{ outcome = 'AccessDenied'; reason = 'WmiAccessDenied' }
            }
            if ($category -eq 'OperationTimeout' -or $identity -match '0x(800705B4|80043001)') {
                return @{ outcome = 'TimedOut'; reason = 'WmiTimedOut' }
            }
            if ($category -in @('ResourceUnavailable','ConnectionError','OpenError') -or
                $cimStatus -in @('InvalidClass','InvalidNamespace','NotSupported') -or
                $identity -match '0x(800706BA|8004100E|80041010)') {
                return @{ outcome = 'Error'; reason = 'WmiUnavailable' }
            }
            return @{ outcome = 'Error'; reason = 'WmiQueryError' }
        }

        $result = @{
            outcome = 'Observed'; reason = $null
            session = CheckValue 'NotApplicable'
            application = CheckValue 'NotApplicable'
            printerQueue = CheckValue 'NotApplicable'
        }
        $connection = $null
        try {
            $option = New-CimSessionOption -Protocol Dcom -PacketPrivacy
            $connection = New-CimSession -ComputerName $env:FLEETWATCH_WMI_ADDRESS -SessionOption $option -OperationTimeoutSec $timeout

            $failures = @()
            $successful = 0
            if ($profile.inspectSession) {
                try {
                    $computer = Get-CimInstance -CimSession $connection -ClassName Win32_ComputerSystem -Property UserName -OperationTimeoutSec $timeout |
                        Select-Object -First 1
                    if ($null -eq $computer) {
                        $result.session = CheckValue 'Unknown' 'SessionUnobservable'
                    } elseif ([string]::IsNullOrWhiteSpace($computer.UserName)) {
                        $result.session = CheckValue 'Absent' 'SessionMissing'
                    } else {
                        $result.session = CheckValue 'Present'
                    }
                    ++$successful
                } catch {
                    $failure = ClassifyFailure $_
                    $failures += $failure
                    $result.session = CheckValue 'Unknown' $failure.reason
                }
            }

            if ($inspectApps) {
                try {
                    $processes = @(Get-CimInstance -CimSession $connection -ClassName Win32_Process -Property Name -OperationTimeoutSec $timeout)
                    $matched = $processes | Where-Object { $_.Name -in $profile.expectedProcesses } | Select-Object -First 1
                    if ($null -eq $matched) {
                        $result.application = CheckValue 'Absent' 'ExpectedProcessMissing'
                    } else {
                        $result.application = CheckValue 'Present'
                    }
                    ++$successful
                } catch {
                    $failure = ClassifyFailure $_
                    $failures += $failure
                    $result.application = CheckValue 'Unknown' $failure.reason
                }
            }

            if ($inspectQueue) {
                try {
                    $queues = @(Get-CimInstance -CimSession $connection -ClassName Win32_Printer -Property Name,WorkOffline,PrinterStatus,DetectedErrorState -OperationTimeoutSec $timeout)
                    $queue = $queues | Where-Object { $_.Name -eq $profile.expectedPrinterQueue } | Select-Object -First 1
                    if ($null -eq $queue) {
                        $result.printerQueue = CheckValue 'Absent' 'PrinterQueueMissing'
                    } elseif ($queue.WorkOffline -or $queue.PrinterStatus -eq 7 -or $queue.DetectedErrorState -eq 9) {
                        $result.printerQueue = CheckValue 'Absent' 'PrinterQueueReportedOffline'
                    } elseif ($queue.PrinterStatus -eq 6 -or $queue.DetectedErrorState -in @(4, 6, 7, 8, 11)) {
                        $result.printerQueue = CheckValue 'Absent' 'PrinterQueueReportedProblem'
                    } elseif ($queue.PrinterStatus -in @(3, 4, 5)) {
                        $result.printerQueue = CheckValue 'Present'
                    } else {
                        $result.printerQueue = CheckValue 'Unknown' 'PrinterQueueStatusUnknown'
                    }
                    ++$successful
                } catch {
                    $failure = ClassifyFailure $_
                    $failures += $failure
                    $result.printerQueue = CheckValue 'Unknown' $failure.reason
                }
            }

            if ($successful -eq 0 -and $failures.Count -gt 0) {
                $kinds = @($failures | ForEach-Object { $_.outcome } | Select-Object -Unique)
                if ($kinds.Count -eq 1) {
                    $result.outcome = $kinds[0]
                    $result.reason = $failures[0].reason
                } else {
                    $result.outcome = 'Error'
                    $result.reason = 'WmiQueryError'
                }
            }
        } catch {
            $failure = ClassifyFailure $_
            $result.outcome = $failure.outcome
            $result.reason = $failure.reason
            if ($profile.inspectSession) { $result.session = CheckValue 'Unknown' $failure.reason }
            if ($inspectApps) { $result.application = CheckValue 'Unknown' $failure.reason }
            if ($inspectQueue) { $result.printerQueue = CheckValue 'Unknown' $failure.reason }
        } finally {
            if ($null -ne $connection) { Remove-CimSession $connection -ErrorAction SilentlyContinue }
        }
        $result | ConvertTo-Json -Depth 4 -Compress
        """));
}
