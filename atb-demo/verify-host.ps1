param(
    [Parameter(Mandatory = $true)]
    [string]$Url,

    [Parameter(Mandatory = $true)]
    [string]$HostDll
)

$ErrorActionPreference = "Stop"
$baseUrl = $Url.TrimEnd("/") + "/"

function Get-FileSha256([string]$Path) {
    $sha = [System.Security.Cryptography.SHA256]::Create()
    $stream = [System.IO.File]::OpenRead($Path)
    try {
        return ([System.BitConverter]::ToString($sha.ComputeHash($stream))).Replace("-", "").ToLowerInvariant()
    }
    finally {
        $stream.Dispose()
        $sha.Dispose()
    }
}


try {
    $build = Invoke-RestMethod -UseBasicParsing -Uri ($baseUrl + "api/build") -TimeoutSec 5
    foreach ($hashName in @("appJsSha256", "appModulesSha256", "stylesCssSha256", "hostAssemblySha256")) {
        if (-not $build.$hashName -or $build.$hashName.Length -ne 64) {
            throw "Host did not report a valid $hashName."
        }
    }

    $page = Invoke-WebRequest -UseBasicParsing -Uri $baseUrl -TimeoutSec 5
    $jsMatch = [regex]::Match($page.Content, 'app[.]js[?]v=([a-f0-9]{64})')
    $cssMatch = [regex]::Match($page.Content, 'styles[.]css[?]v=([a-f0-9]{64})')
    if (-not $jsMatch.Success -or -not $cssMatch.Success) {
        throw "Served index.html does not contain content-addressed JS and CSS URLs."
    }
    if ($jsMatch.Groups[1].Value -ne $build.appModulesSha256) {
        throw "index.html app.js cache key does not match the running Host JavaScript module bundle hash."
    }
    if ($cssMatch.Groups[1].Value -ne $build.stylesCssSha256) {
        throw "index.html styles.css cache key does not match the running Host asset hash."
    }

    $jsPath = [System.IO.Path]::GetTempFileName()
    $cssPath = [System.IO.Path]::GetTempFileName()
    try {
        Invoke-WebRequest -UseBasicParsing -Uri ($baseUrl + "app.js?v=" + $build.appJsSha256) -TimeoutSec 5 -OutFile $jsPath
        Invoke-WebRequest -UseBasicParsing -Uri ($baseUrl + "styles.css?v=" + $build.stylesCssSha256) -TimeoutSec 5 -OutFile $cssPath
        $actualJsHash = (Get-FileSha256 $jsPath)
        $actualCssHash = (Get-FileSha256 $cssPath)
        if ($actualJsHash -ne $build.appJsSha256) {
            throw "Fetched app.js bytes do not match the Host-reported SHA-256."
        }
        if ($actualCssHash -ne $build.stylesCssSha256) {
            throw "Fetched styles.css bytes do not match the Host-reported SHA-256."
        }

        $script = Get-Content -LiteralPath $jsPath -Raw -Encoding UTF8
        $moduleImports = @([regex]::Matches($script, 'from\s+["'']([^"'']+\.js)["'']') | ForEach-Object { $_.Groups[1].Value })
        foreach ($required in @('/js/core/dom.js', '/js/core/app-store.js', '/js/features/application-shell.js',
                               '/js/features/preparation-editor.js', '/js/features/battle-composer.js')) {
            if ($moduleImports -notcontains $required) {
                throw "The served composition root does not import $required."
            }
            $moduleResponse = Invoke-WebRequest -UseBasicParsing -Uri ($baseUrl.TrimEnd('/') + $required + '?v=' + $build.appModulesSha256) -TimeoutSec 5
            if ($moduleResponse.StatusCode -ne 200 -or -not $moduleResponse.Content) {
                throw "The imported module $required was not served by the running Host."
            }
        }
    }
    finally {
        Remove-Item -LiteralPath $jsPath, $cssPath -Force -ErrorAction SilentlyContinue
    }

    if (-not (Test-Path -LiteralPath $HostDll -PathType Leaf)) {
        throw "Expected Host assembly does not exist: $HostDll"
    }
    $localAssemblyHash = (Get-FileSha256 $HostDll)
    if ($localAssemblyHash -ne $build.hostAssemblySha256) {
        throw "Running Host assembly hash does not match the DLL at the launcher path."
    }

    Write-Host "[ATB Duel] Runtime identity verified."
    Write-Host ("[ATB Duel] Git/build ID: " + $build.buildId)
    Write-Host ("[ATB Duel] Host assembly SHA-256: " + $build.hostAssemblySha256)
    Write-Host ("[ATB Duel] app.js SHA-256: " + $build.appJsSha256)
    Write-Host ("[ATB Duel] styles.css SHA-256: " + $build.stylesCssSha256)
    Write-Host ("[ATB Duel] Host PID: " + $build.processId)
    exit 0
}
catch {
    Write-Error ("[ATB Duel] Runtime identity verification failed: " + $_.Exception.Message)
    exit 1
}
