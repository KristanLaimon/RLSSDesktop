param([switch]$RequireSdl)

$ErrorActionPreference = 'Stop'
$workspace = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$output = Join-Path $workspace ('.runtime-test-' + [Guid]::NewGuid().ToString('N'))
$previousPath = $env:PATH
$msys2Root = if ($env:MSYS2_ROOT) { $env:MSYS2_ROOT } else { 'C:\msys64' }
$bin = Join-Path $msys2Root 'ucrt64/bin'
$sdl = Join-Path $workspace '.cache/sdl3/prefix'
$hasSdl = Test-Path -LiteralPath "$sdl/bin/SDL3.dll"
if ($RequireSdl -and -not $hasSdl) {
    throw "SDL3.dll is required for the virtual controller tests: $sdl/bin/SDL3.dll"
}
$flags = @('-Isrc/src', '-D_WIN32_WINNT=0x0A00', '-DWINVER=0x0A00',
           '-ffunction-sections', '-fdata-sections')
$libraries = @('-Wl,--gc-sections', '-lglfw3', '-lonecore', '-lws2_32', '-ladvapi32',
               '-lpsapi', '-lwinmm', '-lntdll', '-lgdi32', '-liphlpapi', '-lshell32')

function Invoke-RuntimeTestCommand([string]$program, [string[]]$arguments) {
    & $program @arguments
    if ($LASTEXITCODE -ne 0) {
        throw "Falló $program con código $LASTEXITCODE"
    }
}

Push-Location -LiteralPath $workspace
try {
    $env:PATH = "$bin;$sdl/bin;$env:PATH"
    New-Item -ItemType Directory -Path $output | Out-Null
    $hostObject = Join-Path $output 'lunaria_windows.o'
    Invoke-RuntimeTestCommand gcc.exe ($flags + @('-c', 'src/src/lunaria_windows.c', '-o', $hostObject))
    $epicObject = Join-Path $output 'luna_epic_windows.o'
    Invoke-RuntimeTestCommand gcc.exe ($flags + @('-c', 'src/src/luna_epic_windows.c', '-o', $epicObject))
    foreach ($name in @('file_identity', 'random_fd', 'socket_options', 'poll', 'timezone',
                         'rlimit', 'audio_clock', 'browser', 'epic_return', 'resident', 'gamepad', 'goal_speed', 'window_fit', 'angle_cache', 'rlssmap')) {
        $source = "src/test/sideswipe_${name}_test"
        $exe = Join-Path $output "$name.exe"
        if (Test-Path -LiteralPath "$source.cpp") {
            $testFlags = @()
            if ($name -eq 'angle_cache') { $testFlags = @('-lz') }
            if ($name -eq 'gamepad' -and $hasSdl) {
                $testFlags = @('-DLUNARIA_SDL_GAMEPADS', "-I$sdl/include", "-L$sdl/lib", '-lSDL3')
            }
            Invoke-RuntimeTestCommand g++.exe ($flags + @('-std=c++20', "$source.cpp", '-o', $exe, '-lws2_32') + $testFlags)
        } else {
            $objects = if ($name -eq 'epic_return') { @($epicObject) } else { @($hostObject) }
            Invoke-RuntimeTestCommand gcc.exe ($flags + @("$source.c") + $objects + @('-o', $exe) + $libraries)
        }
        Push-Location -LiteralPath $output
        try { Invoke-RuntimeTestCommand $exe } finally { Pop-Location }
    }
} finally {
    $env:PATH = $previousPath
    Pop-Location
    if (Test-Path -LiteralPath $output) {
        $resolved = (Resolve-Path -LiteralPath $output).Path
        if ((Split-Path $resolved -Parent) -ne $workspace -or
            (Split-Path $resolved -Leaf) -notmatch '^\.runtime-test-[0-9a-f]{32}$') {
            throw "Ruta inesperada para las pruebas temporales $resolved"
        }
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
