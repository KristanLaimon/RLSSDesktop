param([string]$Map = (Join-Path $PSScriptRoot 'maps/floating-goals.rlssmap'))

$ErrorActionPreference = 'Stop'
$runtimeDir = Join-Path $PSScriptRoot '.cache/dev-runtime'
$runtimeExe = Join-Path $runtimeDir 'lunaria-sideswipe.exe'
$gameApk = Join-Path $PSScriptRoot 'RL_Sideswipe.apk'
$dataRoot = Join-Path $runtimeDir 'rlssmap-data'
$msys2Root = if ($env:MSYS2_ROOT) { $env:MSYS2_ROOT } else { 'C:\msys64' }
$toolchainBin = Join-Path $msys2Root 'ucrt64/bin'
$certificateBundle = Join-Path $msys2Root 'ucrt64/etc/ssl/cert.pem'

if ([IO.Path]::GetExtension($Map) -ine '.rlssmap') { throw 'Expected a .rlssmap file.' }
foreach ($path in @($Map, $runtimeExe, $gameApk, $toolchainBin, $certificateBundle)) {
    if (-not (Test-Path -LiteralPath $path)) { throw "Required file or directory not found: $path" }
}
$mapData = Get-Content -LiteralPath $Map -Raw | ConvertFrom-Json
$assetPath = '^/Game/[A-Za-z0-9_/]+(?:\.[A-Za-z0-9_]+)?$'
if ($mapData.version -ne 1 -or $mapData.arena -isnot [string] -or $mapData.gameMode -isnot [string] -or
    $mapData.arena -notmatch $assetPath -or $mapData.gameMode -notmatch $assetPath -or
    @($mapData.PSObject.Properties.Name | Where-Object { $_ -notin @('version', 'arena', 'gameMode') }).Count -ne 0) {
    throw 'Invalid .rlssmap: expected version 1 and Unreal asset paths for arena and gameMode.'
}

$configDir = Join-Path $dataRoot 'data/com.Psyonix.RL2D/files/UE4Game/RL2D/RL2D/Saved/Config/Android'
New-Item -ItemType Directory -Path $configDir -Force | Out-Null
@(
    '[/Script/EngineSettings.GameMapsSettings]'
    "GameDefaultMap=$($mapData.arena)"
    "LocalMapOptions=?game=$($mapData.gameMode)"
) | Set-Content -LiteralPath (Join-Path $configDir 'Engine.ini') -Encoding ASCII

$settings = @{
    PATH = "$toolchainBin;$env:PATH"
    SSL_CERT_FILE = $certificateBundle
    LUNARIA_GUEST_LIBC = '0'
    LUNARIA_GL_BATCH = '1'
    LUNARIA_A64_FASTMEM = '1'
    LUNARIA_TIMER_1MS = '1'
    LUNARIA_SIDESWIPE_ASTC = '1'
    LUNARIA_COMPOSITOR = '0'
    LUNARIA_RESIZE_MODE = 'fit'
    LUNARIA_NET = '0'
    LUNARIA_RLSSMAP = '1'
}
$previousSettings = @{}
foreach ($name in $settings.Keys) {
    $previousSettings[$name] = [Environment]::GetEnvironmentVariable($name, 'Process')
    [Environment]::SetEnvironmentVariable($name, $settings[$name], 'Process')
}
try {
    Push-Location -LiteralPath $runtimeDir
    try {
        & $runtimeExe --data-root $dataRoot $gameApk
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
