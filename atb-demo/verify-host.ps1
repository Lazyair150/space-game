param(
    [Parameter(Mandatory = $true)]
    [string]$Url
)

$ErrorActionPreference = "Stop"
$baseUrl = $Url.TrimEnd("/") + "/"

try {
    $build = Invoke-RestMethod -UseBasicParsing -Uri ($baseUrl + "api/build") -TimeoutSec 5
    if (-not $build.appJsSha256 -or $build.appJsSha256.Length -ne 64) {
        throw "Host did not report a valid app.js SHA-256."
    }

    $page = Invoke-WebRequest -UseBasicParsing -Uri $baseUrl -TimeoutSec 5
    $match = [regex]::Match($page.Content, 'app\.js\?v=([a-f0-9]{64})')
    if (-not $match.Success) {
        throw "Served index.html does not contain the content-addressed app.js URL."
    }
    if ($match.Groups[1].Value -ne $build.appJsSha256) {
        throw "index.html app.js cache key does not match the running Host asset hash."
    }

    $asset = Invoke-WebRequest -UseBasicParsing -Uri ($baseUrl + "app.js?v=" + $build.appJsSha256) -TimeoutSec 5
    $bytes = [System.Text.Encoding]::UTF8.GetBytes($asset.Content)
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        $actualHash = ([System.BitConverter]::ToString($sha.ComputeHash($bytes))).Replace("-", "").ToLowerInvariant()
    }
    finally {
        $sha.Dispose()
    }
    if ($actualHash -ne $build.appJsSha256) {
        throw "Fetched app.js bytes do not match the SHA-256 reported by the Host."
    }

    Write-Host "[ATB Duel] Runtime identity verified."
    Write-Host ("[ATB Duel] Git/build ID: " + $build.buildId)
    Write-Host ("[ATB Duel] Host assembly SHA-256: " + $build.hostAssemblySha256)
    Write-Host ("[ATB Duel] app.js SHA-256: " + $build.appJsSha256)
    Write-Host ("[ATB Duel] Host PID: " + $build.processId)
    exit 0
}
catch {
    Write-Error ("[ATB Duel] Runtime identity verification failed: " + $_.Exception.Message)
    exit 1
}
