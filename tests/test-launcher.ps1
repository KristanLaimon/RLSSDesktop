$ErrorActionPreference = 'Stop'
$workspace = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$fixture = Join-Path $workspace ('.launcher-test-' + [Guid]::NewGuid().ToString('N'))
$runtime = Join-Path $fixture 'requirements/lunaria/lunaria-2026-12-12-windows-x86_64'
$toolchain = Join-Path $fixture 'msys64/ucrt64/bin'
$ssl = Join-Path $fixture 'msys64/ucrt64/etc/ssl'
$probe = Join-Path $runtime 'lunaria-sideswipe.exe'
$msys2Root = if ($env:MSYS2_ROOT) { $env:MSYS2_ROOT } else { 'C:\msys64' }
$gcc = Join-Path $msys2Root 'ucrt64/bin/gcc.exe'
$previousPath = $env:PATH
$previousGLBatch = $env:LUNARIA_GL_BATCH
$previousMsys2Root = $env:MSYS2_ROOT

try {
    New-Item -ItemType Directory -Path $runtime, $toolchain, $ssl | Out-Null
    $env:MSYS2_ROOT = Join-Path $fixture 'msys64'
    Copy-Item -LiteralPath (Join-Path $workspace 'Run-Sideswipe.ps1') -Destination $fixture
    New-Item -ItemType File -Path (Join-Path $fixture 'RL_Sideswipe.apk'), (Join-Path $ssl 'cert.pem') | Out-Null
    $returnHandler = Join-Path $runtime 'lunaria-epic-return.exe'
    New-Item -ItemType File -Path $returnHandler | Out-Null
    $env:PATH = "$(Split-Path $gcc);$env:PATH"
    $env:LUNARIA_GL_BATCH = $null
    & $gcc (Join-Path $PSScriptRoot 'launcher_probe.c') -o $probe
    if ($LASTEXITCODE -ne 0) { throw 'No se pudo compilar la prueba del lanzador.' }

    $output = & powershell.exe -NoProfile -File (Join-Path $fixture 'Run-Sideswipe.ps1')
    if ($LASTEXITCODE -ne 37) { throw "Código de salida incorrecto: $LASTEXITCODE" }
    $expected = @(
        "cwd=$runtime", "apk=$(Join-Path $fixture 'RL_Sideswipe.apk')",
        "SSL_CERT_FILE=$(Join-Path $ssl 'cert.pem')", 'LUNARIA_GUEST_LIBC=0',
        'LUNARIA_GL_BATCH=1',
        'LUNARIA_A64_FASTMEM=1', 'LUNARIA_SIDESWIPE_ASTC=1', 'LUNARIA_COMPOSITOR=0', 'LUNARIA_RESIZE_MODE=fit',
        'LUNARIA_LOCALE=es-MX', 'LUNARIA_TIMEZONE=America/Chihuahua',
        'LUNARIA_SHOW_FPS=1', 'LUNARIA_EPIC_BROWSER=1', 'LUNARIA_EPIC_RETURN=1',
        'LUNARIA_TIMER_1MS=1'
    )
    foreach ($line in $expected) {
        if ($line -notin $output) { throw "Falta la salida esperada: $line" }
    }
    $hidden = & powershell.exe -NoProfile -File (Join-Path $fixture 'Run-Sideswipe.ps1') -HideFps
    if ($LASTEXITCODE -ne 37 -or 'LUNARIA_SHOW_FPS=0' -notin $hidden) { throw 'Falló -HideFps.' }
    $callerProbe = @'
$ErrorActionPreference = 'Stop'
$env:LUNARIA_GUEST_LIBC = 'sentinel-libc'
$env:LUNARIA_GL_BATCH = '0'
$env:SSL_CERT_FILE = 'sentinel-cert'
$env:LUNARIA_LOCALE = 'sentinel-locale'
$env:LUNARIA_EPIC_BROWSER = '0'
$originalPath = $env:PATH
$originalLocation = (Get-Location).Path
$output = & (Join-Path $PSScriptRoot 'Run-Sideswipe.ps1')
if ($LASTEXITCODE -ne 37 -or 'LUNARIA_GL_BATCH=0' -notin $output -or $env:LUNARIA_GL_BATCH -ne '0' -or
    $env:LUNARIA_GUEST_LIBC -ne 'sentinel-libc' -or
    $env:LUNARIA_LOCALE -ne 'sentinel-locale' -or $env:LUNARIA_EPIC_BROWSER -ne '0' -or
    $env:SSL_CERT_FILE -ne 'sentinel-cert' -or $env:PATH -ne $originalPath -or
    (Get-Location).Path -ne $originalLocation) { exit 1 }
exit 0
'@
    $callerProbePath = Join-Path $fixture 'caller-probe.ps1'
    Set-Content -LiteralPath $callerProbePath -Value $callerProbe -Encoding UTF8
    & powershell.exe -NoProfile -File $callerProbePath
    if ($LASTEXITCODE -ne 0) { throw 'El lanzador no restauró el entorno o el directorio del proceso llamador.' }
    foreach ($missingPath in @($returnHandler, (Join-Path $ssl 'cert.pem'))) {
        Remove-Item -LiteralPath $missingPath
        $previousErrorPreference = $ErrorActionPreference
        try {
            $ErrorActionPreference = 'Continue'
            $failure = & powershell.exe -NoProfile -File (Join-Path $fixture 'Run-Sideswipe.ps1') 2>&1
            $failureCode = $LASTEXITCODE
        } finally {
            $ErrorActionPreference = $previousErrorPreference
        }
        if ($failureCode -eq 0 -or ($failure | Where-Object { "$_" -like 'cwd=*' })) {
            throw "El lanzador no detectó que faltaba $missingPath"
        }
        New-Item -ItemType File -Path $missingPath | Out-Null
    }
    Write-Output 'Launcher environment, exit status, missing Epic handler and missing certificate passed'
} finally {
    $env:PATH = $previousPath
    $env:LUNARIA_GL_BATCH = $previousGLBatch
    $env:MSYS2_ROOT = $previousMsys2Root
    if (Test-Path -LiteralPath $fixture) {
        $resolved = (Resolve-Path -LiteralPath $fixture).Path
        $expectedPrefix = [System.IO.Path]::GetFullPath($workspace).TrimEnd('\') + '\.launcher-test-'
        if (-not $resolved.StartsWith($expectedPrefix, [System.StringComparison]::OrdinalIgnoreCase)) {
            throw "Directorio temporal inesperado; no se eliminará: $resolved"
        }
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
