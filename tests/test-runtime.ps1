$ErrorActionPreference = 'Stop'
$workspace = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$output = Join-Path $workspace ('.runtime-test-' + [Guid]::NewGuid().ToString('N'))
$previousPath = $env:PATH
$bin = Join-Path $workspace 'msys64/ucrt64/bin'
$flags = @('-Ilunaria-source/src', '-D_WIN32_WINNT=0x0A00', '-DWINVER=0x0A00',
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
    $env:PATH = "$bin;$env:PATH"
    New-Item -ItemType Directory -Path $output | Out-Null
    $hostObject = Join-Path $output 'lunaria_windows.o'
    Invoke-RuntimeTestCommand gcc.exe ($flags + @('-c', 'lunaria-source/src/lunaria_windows.c', '-o', $hostObject))
    foreach ($name in @('file_identity', 'random_fd', 'socket_options', 'poll', 'timezone',
                         'rlimit', 'audio_clock', 'browser', 'resident', 'gamepad', 'window_fit')) {
        $source = "lunaria-source/test/sideswipe_${name}_test"
        $exe = Join-Path $output "$name.exe"
        if (Test-Path -LiteralPath "$source.cpp") {
            Invoke-RuntimeTestCommand g++.exe ($flags + @('-std=c++20', "$source.cpp", '-o', $exe, '-lws2_32'))
        } else {
            Invoke-RuntimeTestCommand gcc.exe ($flags + @("$source.c", $hostObject, '-o', $exe) + $libraries)
        }
        Invoke-RuntimeTestCommand $exe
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
