$ErrorActionPreference = 'Stop'
$workspace = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$fixture = Join-Path $workspace ('.training-test-' + [Guid]::NewGuid().ToString('N'))
$runtime = Join-Path $fixture '.cache/dev-runtime'
$toolchain = Join-Path $fixture 'msys64/ucrt64/bin'
$ssl = Join-Path $fixture 'msys64/ucrt64/etc/ssl'
$gccRoot = if ($env:MSYS2_ROOT) { $env:MSYS2_ROOT } else { 'C:\msys64' }
$gcc = Join-Path $gccRoot 'ucrt64/bin/gcc.exe'
$previousRoot = $env:MSYS2_ROOT
$previousPath = $env:PATH

try {
    New-Item -ItemType Directory -Path $runtime, $toolchain, $ssl | Out-Null
    Copy-Item (Join-Path $workspace 'Run-Training.ps1') $fixture
    Copy-Item (Join-Path $workspace 'maps') $fixture -Recurse
    New-Item -ItemType File -Path (Join-Path $fixture 'RL_Sideswipe.apk'), (Join-Path $ssl 'cert.pem') | Out-Null
    $env:MSYS2_ROOT = Join-Path $fixture 'msys64'
    $env:PATH = "$(Split-Path $gcc);$env:PATH"
    @'
#include <stdlib.h>
#include <string.h>
int main(int argc, char **argv) {
  const char *net = getenv("LUNARIA_NET"), *map = getenv("LUNARIA_RLSSMAP");
  return argc == 4 && !strcmp(argv[1], "--data-root") && net && !strcmp(net, "0") &&
         map && !strcmp(map, "1") ? 37 : 1;
}
'@ | Set-Content -LiteralPath (Join-Path $fixture 'probe.c') -Encoding ASCII
    & $gcc (Join-Path $fixture 'probe.c') -o (Join-Path $runtime 'lunaria-sideswipe.exe')
    if ($LASTEXITCODE -ne 0) { throw 'Could not compile the training launcher probe.' }
    & powershell.exe -NoProfile -File (Join-Path $fixture 'Run-Training.ps1')
    if ($LASTEXITCODE -ne 37) { throw 'Training launcher did not pass the offline environment and data root.' }
    $config = Join-Path $runtime 'rlssmap-data/data/com.Psyonix.RL2D/files/UE4Game/RL2D/RL2D/Saved/Config/Android/Engine.ini'
    $content = Get-Content -LiteralPath $config -Raw
    if ($content -notmatch 'GameDefaultMap=/Game/RL2D/Maps/Arenas/SC_Field/Stadium_Basic_P' -or
        $content -notmatch 'LocalMapOptions=\?game=/Game/RL2D/Core/GameModes/Soccar/Variants/BP_Soccar_FloatingGoals') {
        throw 'Training launcher did not write the requested arena and game mode.'
    }
    $invalid = Join-Path $fixture 'invalid.rlssmap'
    '{"version":1,"arena":"/Game/A","gameMode":"/Game/B","goalHeight":100}' | Set-Content $invalid
    $ErrorActionPreference = 'Continue'
    & powershell.exe -NoProfile -File (Join-Path $fixture 'Run-Training.ps1') -Map $invalid 2>$null
    $invalidCode = $LASTEXITCODE
    $ErrorActionPreference = 'Stop'
    if ($invalidCode -eq 0 -or $invalidCode -eq 37) { throw 'Unsupported map fields were accepted.' }
    Write-Output 'Offline training launcher and map validation passed'
} finally {
    $env:MSYS2_ROOT = $previousRoot
    $env:PATH = $previousPath
    if (Test-Path -LiteralPath $fixture) {
        $resolved = (Resolve-Path -LiteralPath $fixture).Path
        if ((Split-Path $resolved -Parent) -ne $workspace -or
            (Split-Path $resolved -Leaf) -notmatch '^\.training-test-[0-9a-f]{32}$') {
            throw "Unexpected test directory: $resolved"
        }
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
