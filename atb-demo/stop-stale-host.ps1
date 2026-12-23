param(
    [Parameter(Mandatory = $true)][string]$HostDll,
    [Parameter(Mandatory = $true)][int]$Port
)

$target = [System.IO.Path]::GetFullPath($HostDll)
$listeners = @(Get-NetTCPConnection -State Listen -LocalPort $Port -ErrorAction SilentlyContinue)
if ($listeners.Count -eq 0) {
    exit 0
}

$processes = @{}
foreach ($listener in $listeners) {
    $process = Get-CimInstance Win32_Process -Filter ("ProcessId = " + $listener.OwningProcess) -ErrorAction SilentlyContinue
    if ($null -eq $process) {
        Write-Error ("Cannot inspect listener PID " + $listener.OwningProcess + " on port " + $Port + ".")
        exit 2
    }

    $processes[[string]$process.ProcessId] = $process
}

$owned = @($processes.Values | Where-Object {
    $_.CommandLine -and $_.CommandLine.IndexOf($target, [System.StringComparison]::OrdinalIgnoreCase) -ge 0
})
if ($owned.Count -ne $processes.Count) {
    $details = ($processes.Values | ForEach-Object {
        "PID " + $_.ProcessId + ": " + $_.CommandLine
    }) -join [Environment]::NewLine
    Write-Error ("Port " + $Port + " is occupied by a process that is not this repository's Host. It was not terminated." + [Environment]::NewLine + $details)
    exit 3
}

foreach ($process in $owned) {
    Write-Host ("Stopping stale ATB Host PID " + $process.ProcessId + " running " + $target)
    Stop-Process -Id $process.ProcessId -Force -ErrorAction Stop
}

$deadline = [DateTime]::UtcNow.AddSeconds(5)
do {
    Start-Sleep -Milliseconds 200
    $remaining = @(Get-NetTCPConnection -State Listen -LocalPort $Port -ErrorAction SilentlyContinue)
} while ($remaining.Count -gt 0 -and [DateTime]::UtcNow -lt $deadline)

if ($remaining.Count -gt 0) {
    Write-Error ("Port " + $Port + " is still occupied after stopping the stale Host.")
    exit 4
}

Write-Host ("Port " + $Port + " is ready for the current build.")
exit 0
