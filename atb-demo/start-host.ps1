param(
    [Parameter(Mandatory = $true)]
    [string]$HostDll,
    [Parameter(Mandatory = $true)]
    [string]$HostDirectory
)

$ErrorActionPreference = "Stop"
$dotnet = (Get-Command dotnet -ErrorAction Stop).Source
$resolvedDll = [System.IO.Path]::GetFullPath($HostDll)
$resolvedDirectory = [System.IO.Path]::GetFullPath($HostDirectory)

if (-not (Test-Path -LiteralPath $resolvedDll -PathType Leaf)) {
    throw "Host DLL does not exist: $resolvedDll"
}
if (-not (Test-Path -LiteralPath $resolvedDirectory -PathType Container)) {
    throw "Host working directory does not exist: $resolvedDirectory"
}

# Start-Process detaches the interactive Host from CI/pipeline stdin handles.
# This prevents .NET from exiting with "Input redirection is not supported".
$process = Start-Process -FilePath $dotnet -ArgumentList @("`"$resolvedDll`"") -WorkingDirectory $resolvedDirectory -WindowStyle Normal -PassThru
if ($null -eq $process) {
    throw "Windows did not create the Host process."
}

Write-Host "Started AtbDuel Host PID $($process.Id)."
