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
function Assert-MapFields($value, [string[]]$names, [string]$label) {
    if ($null -eq $value -or $value -isnot [PSCustomObject] -or
        @($value.PSObject.Properties.Name | Where-Object { $_ -cnotin $names }).Count -ne 0) {
        throw "Invalid .rlssmap: $label has unsupported fields."
    }
    foreach ($name in $names) {
        if ($null -eq $value.PSObject.Properties[$name]) { throw "Invalid .rlssmap: $label is missing $name." }
    }
}
function Get-MapNumber($value, [double]$min, [double]$max, [string]$label) {
    if ($value -is [bool] -or $value -isnot [ValueType]) { throw "Invalid .rlssmap: $label must be a number." }
    $number = [double]$value
    if ([double]::IsNaN($number) -or [double]::IsInfinity($number) -or $number -lt $min -or $number -gt $max) {
        throw "Invalid .rlssmap: $label is outside its allowed range."
    }
    return $number
}

$runtimeMapData = $null
if ($mapData.version -is [bool] -or $mapData.version -isnot [ValueType]) {
    throw 'Invalid .rlssmap: version must be a number.'
}
if ($mapData.version -eq 1) {
    Assert-MapFields $mapData @('version', 'arena', 'gameMode') 'map'
    if ($mapData.arena -isnot [string] -or $mapData.gameMode -isnot [string] -or
        $mapData.arena -cnotmatch $assetPath -or $mapData.gameMode -cnotmatch $assetPath) {
        throw 'Invalid .rlssmap: expected Unreal asset paths for arena and gameMode.'
    }
    $arena = $mapData.arena
    $gameMode = $mapData.gameMode
} elseif ($mapData.version -eq 2) {
    Assert-MapFields $mapData @('version', 'name', 'field', 'ball', 'car', 'goals', 'platforms') 'map'
    Assert-MapFields $mapData.field @('width', 'height', 'floor') 'field'
    Assert-MapFields $mapData.ball @('x', 'y', 'radius') 'ball'
    Assert-MapFields $mapData.car @('x', 'y') 'car'
    Assert-MapFields $mapData.goals @('left', 'right') 'goals'
    Assert-MapFields $mapData.goals.left @('top', 'height', 'depth') 'left goal'
    Assert-MapFields $mapData.goals.right @('top', 'height', 'depth') 'right goal'
    if ($mapData.name -isnot [string] -or -not $mapData.name.Trim() -or $mapData.name.Length -gt 80 -or
        $mapData.platforms -isnot [array] -or $mapData.platforms.Count -gt 20) {
        throw 'Invalid .rlssmap: invalid name or platform list.'
    }
    $width = Get-MapNumber $mapData.field.width 600 2400 'field width'
    $height = Get-MapNumber $mapData.field.height 400 1400 'field height'
    if ([math]::Floor($width) -ne $width -or [math]::Floor($height) -ne $height) { throw 'Invalid .rlssmap: field dimensions must be whole numbers.' }
    $floor = Get-MapNumber $mapData.field.floor 250 ($height - 20) 'floor'
    $radius = Get-MapNumber $mapData.ball.radius 12 80 'ball radius'
    $numbers = [System.Collections.Generic.List[double]]::new()
    foreach ($number in @($width, $height, $floor,
        (Get-MapNumber $mapData.ball.x $radius ($width - $radius) 'ball x'),
        (Get-MapNumber $mapData.ball.y $radius ($floor - $radius) 'ball y'), $radius,
        (Get-MapNumber $mapData.car.x 25 ($width - 25) 'car x'),
        (Get-MapNumber $mapData.car.y 15 ($floor - 15) 'car y'))) { $numbers.Add($number) }
    foreach ($goal in @($mapData.goals.left, $mapData.goals.right)) {
        $top = Get-MapNumber $goal.top 0 ($floor - 50) 'goal top'
        $numbers.Add($top)
        $numbers.Add((Get-MapNumber $goal.height 50 ($floor - $top) 'goal height'))
        $numbers.Add((Get-MapNumber $goal.depth 40 ($width / 4) 'goal depth'))
    }
    $numbers.Add($mapData.platforms.Count)
    foreach ($platform in $mapData.platforms) {
        Assert-MapFields $platform @('x', 'y', 'width', 'height') 'platform'
        $x = Get-MapNumber $platform.x 0 ($width - 20) 'platform x'
        $y = Get-MapNumber $platform.y 0 ($floor - 5) 'platform y'
        $numbers.Add($x)
        $numbers.Add($y)
        $numbers.Add((Get-MapNumber $platform.width 20 ($width - $x) 'platform width'))
        $numbers.Add((Get-MapNumber $platform.height 5 ($floor - $y) 'platform height'))
    }
    $runtimeMapData = ($numbers | ForEach-Object { $_.ToString('R', [Globalization.CultureInfo]::InvariantCulture) }) -join ' '
    $priorPath = $env:PATH
    try {
        $env:PATH = "$toolchainBin;$env:PATH"
        $capabilities = & $runtimeExe --rlssmap-capabilities 2>$null
        if ($LASTEXITCODE -ne 0 -or 'rlssmap-v2' -notin $capabilities) {
            throw 'This runtime does not support version 2 maps. Rebuild the Sideswipe runtime first.'
        }
    } finally { $env:PATH = $priorPath }
    $arena = '/Game/RL2D/Maps/Arenas/SC_Field/Stadium_Basic_P.Stadium_Basic_P'
    $gameMode = '/Game/RL2D/Core/GameModes/Soccar/Variants/BP_Soccar_FloatingGoals.BP_Soccar_FloatingGoals_C'
} else {
    throw 'Invalid .rlssmap: unsupported version.'
}

$configDir = Join-Path $dataRoot 'data/com.Psyonix.RL2D/files/UE4Game/RL2D/RL2D/Saved/Config/Android'
New-Item -ItemType Directory -Path $configDir -Force | Out-Null
@(
    '[/Script/EngineSettings.GameMapsSettings]'
    "GameDefaultMap=$arena"
    "LocalMapOptions=?game=$gameMode"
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
    LUNARIA_RLSSMAP_DATA = $runtimeMapData
}
if ($runtimeMapData) { $settings.LUNARIA_RLSSDESK_PRESENCE = '1' }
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
