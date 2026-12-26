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
#include <stdio.h>
int main(int argc, char **argv) {
  if (argc == 2 && !strcmp(argv[1], "--rlssmap-capabilities")) {
    if (getenv("RLSS_TEST_OLD_RUNTIME")) return 1;
    puts("rlssmap-v2"); return 0;
  }
  const char *net = getenv("LUNARIA_NET"), *map = getenv("LUNARIA_RLSSMAP");
  const char *data = getenv("LUNARIA_RLSSMAP_DATA");
  if (data) printf("map-data=%s\n", data);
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
    $custom = Join-Path $workspace 'map-maker/examples/highline.rlssmap'
    $customOutput = & powershell.exe -NoProfile -File (Join-Path $fixture 'Run-Training.ps1') -Map $custom
    $expected = 'map-data=1200 700 620 600 330 32 350 585 250 190 90 170 190 90 1 480 465 240 22'
    if ($LASTEXITCODE -ne 37 -or $expected -notin $customOutput) { throw "Custom map was not passed to the runtime: $customOutput" }
    $env:RLSS_TEST_OLD_RUNTIME = '1'
    $ErrorActionPreference = 'Continue'
    & powershell.exe -NoProfile -File (Join-Path $fixture 'Run-Training.ps1') -Map $custom 2>$null
    $oldRuntimeCode = $LASTEXITCODE
    $ErrorActionPreference = 'Stop'
    Remove-Item Env:RLSS_TEST_OLD_RUNTIME
    if ($oldRuntimeCode -eq 0 -or $oldRuntimeCode -eq 37) { throw 'An outdated runtime accepted a version 2 map.' }
    $invalid = Join-Path $fixture 'invalid.rlssmap'
    '{"version":1,"arena":"/Game/A","gameMode":"/Game/B","goalHeight":100}' | Set-Content $invalid
    $ErrorActionPreference = 'Continue'
    & powershell.exe -NoProfile -File (Join-Path $fixture 'Run-Training.ps1') -Map $invalid 2>$null
    $invalidCode = $LASTEXITCODE
    $ErrorActionPreference = 'Stop'
    if ($invalidCode -eq 0 -or $invalidCode -eq 37) { throw 'Unsupported map fields were accepted.' }
    $invalidMap = Get-Content -LiteralPath $custom -Raw | ConvertFrom-Json
    $invalidMap.platforms[0].width = 5000
    $invalidMap | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath $invalid
    $ErrorActionPreference = 'Continue'
    & powershell.exe -NoProfile -File (Join-Path $fixture 'Run-Training.ps1') -Map $invalid 2>$null
    $invalidCode = $LASTEXITCODE
    $ErrorActionPreference = 'Stop'
    if ($invalidCode -eq 0 -or $invalidCode -eq 37) { throw 'An out-of-bounds platform was accepted.' }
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
