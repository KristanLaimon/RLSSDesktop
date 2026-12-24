param([switch]$HideFps)

$ErrorActionPreference = 'Stop'
$projectRoot = $PSScriptRoot
$msys2Root = if ($env:MSYS2_ROOT) { $env:MSYS2_ROOT } else { 'C:\msys64' }
$runtimeDir = Join-Path $projectRoot '.cache/dev-runtime'
$runtimeExe = Join-Path $runtimeDir 'lunaria-sideswipe.exe'
$epicReturn = Join-Path $runtimeDir 'lunaria-epic-return.exe'
$gameApk = Join-Path $projectRoot 'RL_Sideswipe.apk'
$toolchainBin = Join-Path $msys2Root 'ucrt64/bin'
$certificateBundle = Join-Path $msys2Root 'ucrt64/etc/ssl/cert.pem'

foreach ($requiredPath in @($runtimeExe, $epicReturn, $gameApk, $toolchainBin, $certificateBundle)) {
    if (-not (Test-Path -LiteralPath $requiredPath)) {
        if ($requiredPath -eq $runtimeExe -or $requiredPath -eq $epicReturn) {
            throw "No se encontró el runtime de desarrollo ($requiredPath). Ejecuta ./build.ps1 primero."
        }
        throw "No se encontró un archivo o directorio necesario: $requiredPath"
    }
}

$settings = @{
    PATH = "$toolchainBin;$env:PATH"
    SSL_CERT_FILE = $certificateBundle
    LUNARIA_GUEST_LIBC = '0'
    LUNARIA_GL_BATCH = $(if ($env:LUNARIA_GL_BATCH) { $env:LUNARIA_GL_BATCH } else { '1' })
    LUNARIA_A64_FASTMEM = '1'
    LUNARIA_TIMER_1MS = '1'
    LUNARIA_SIDESWIPE_ASTC = '1'
    LUNARIA_COMPOSITOR = '0'
    LUNARIA_RESIZE_MODE = 'fit'
    LUNARIA_LOCALE = 'es-MX'
    LUNARIA_TIMEZONE = 'America/Chihuahua'
    LUNARIA_SHOW_FPS = $(if ($HideFps) { '0' } else { '1' })
    LUNARIA_EPIC_BROWSER = '1'
    LUNARIA_EPIC_RETURN = '1'
}
$previousSettings = @{}
foreach ($name in $settings.Keys) {
    $previousSettings[$name] = [Environment]::GetEnvironmentVariable($name, 'Process')
    [Environment]::SetEnvironmentVariable($name, $settings[$name], 'Process')
}
try {
    Push-Location -LiteralPath $runtimeDir
    try {
        & $runtimeExe $gameApk
        $gameExitCode = $LASTEXITCODE
    } finally {
        Pop-Location
    }
} finally {
    foreach ($name in $settings.Keys) {
        [Environment]::SetEnvironmentVariable($name, $previousSettings[$name], 'Process')
    }
}
exit $gameExitCode
