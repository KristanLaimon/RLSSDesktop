param([switch]$TestEpicReturn)

$ErrorActionPreference = 'Stop'
$workspace = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$output = Join-Path $workspace ('.runtime-test-' + [Guid]::NewGuid().ToString('N'))
$previousPath = $env:PATH
$bin = Join-Path $workspace 'msys64/ucrt64/bin'
$sdl = Join-Path $workspace '.deps/SDL3-3.4.22/x86_64-w64-mingw32'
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
    $env:PATH = "$bin;$sdl/bin;$env:PATH"
    New-Item -ItemType Directory -Path $output | Out-Null
    $cargoArgs = @('--locked', '--release', '--manifest-path', 'lunaria-source/Cargo.toml',
                   '--target', 'x86_64-pc-windows-gnu', '--target-dir', 'lunaria-source/target')
    Invoke-RuntimeTestCommand cargo.exe (@('test', '--all-targets') + $cargoArgs)
    if ($TestEpicReturn) {
        Invoke-RuntimeTestCommand cargo.exe (@('build') + $cargoArgs)
        Copy-Item 'lunaria-source/target/x86_64-pc-windows-gnu/release/lunaria-epic-return.exe' $output
        $receiver = Join-Path $output 'return.exe'
        Invoke-RuntimeTestCommand gcc.exe ($flags + @('lunaria-source/test/sideswipe_return_test.c',
            'lunaria-source/src/luna_epic_windows.c', '-o', $receiver, '-lshell32', '-ladvapi32'))
        # Use a disposable scheme so the test never activates an installed game's association.
        ('eos.' + [Guid]::NewGuid().ToString('N')) | & $receiver
        if ($LASTEXITCODE -ne 0) { throw "Epic return test failed ($LASTEXITCODE)" }
        $pipe = [IO.Pipes.NamedPipeServerStream]::new("Lunaria.Sideswipe.$PID",
            [IO.Pipes.PipeDirection]::InOut, 1, [IO.Pipes.PipeTransmissionMode]::Message,
            [IO.Pipes.PipeOptions]::Asynchronous)
        try {
            $connected = $pipe.WaitForConnectionAsync()
            $uri = 'eos.' + [Guid]::NewGuid().ToString('N') + '://test/timeout'
            $helper = Start-Process -FilePath (Join-Path $output 'lunaria-epic-return.exe') -ArgumentList $PID,$uri -WindowStyle Hidden -PassThru
            # Windows PowerShell needs an open process handle to retain ExitCode.
            $null = $helper.Handle
            if (-not $connected.Wait(5000)) { throw 'Epic helper did not connect' }
            $bytes = New-Object byte[] 8192
            $read = $pipe.ReadAsync($bytes, 0, $bytes.Length)
            if (-not $read.Wait(5000) -or [Text.Encoding]::UTF8.GetString($bytes, 0, $read.Result) -cne $uri) {
                throw 'Unexpected Epic helper message'
            }
            $timer = [Diagnostics.Stopwatch]::StartNew()
            if (-not $helper.WaitForExit(15000) -or $helper.ExitCode -ne 1 -or $timer.ElapsedMilliseconds -lt 9500) {
                throw "Expected timeout without acknowledgement, exit $($helper.ExitCode) after $($timer.ElapsedMilliseconds) ms"
            }
        } finally {
            $pipe.Dispose()
        }
    }
    $hostObject = Join-Path $output 'lunaria_windows.o'
    $rustObject = Join-Path $output 'lunaria_rust.o'
    Invoke-RuntimeTestCommand rustc.exe @('--edition', '2024', '--crate-type', 'lib', '--emit=obj',
        '-C', 'panic=abort', '-O', '--target', 'x86_64-pc-windows-gnu',
        'lunaria-source/src/lib.rs', '-o', $rustObject)
    Invoke-RuntimeTestCommand gcc.exe ($flags + @('-c', 'lunaria-source/src/lunaria_windows.c', '-o', $hostObject))
    foreach ($name in @('file_identity', 'random_fd', 'socket_options', 'poll', 'timezone',
                         'rlimit', 'audio_clock', 'browser', 'resident', 'gamepad', 'window_fit')) {
        $source = "lunaria-source/test/sideswipe_${name}_test"
        $exe = Join-Path $output "$name.exe"
        if (Test-Path -LiteralPath "$source.cpp") {
            $testFlags = @()
            if ($name -eq 'gamepad' -and (Test-Path -LiteralPath "$sdl/bin/SDL3.dll")) {
                $testFlags = @('-DLUNARIA_SDL_GAMEPADS', "-I$sdl/include", "-L$sdl/lib", '-lSDL3')
            }
            Invoke-RuntimeTestCommand g++.exe ($flags + @('-std=c++20', "$source.cpp", $rustObject, '-o', $exe, '-lws2_32') + $testFlags)
        } elseif ($name -eq 'window_fit') {
            Invoke-RuntimeTestCommand gcc.exe ($flags + @("$source.c", $rustObject, '-o', $exe))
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
