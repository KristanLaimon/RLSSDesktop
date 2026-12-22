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
    Invoke-RuntimeTestCommand cargo.exe (@('build', '--lib') + $cargoArgs)
    $rustLibrary = 'lunaria-source/target/x86_64-pc-windows-gnu/release/liblunaria.a'
    $rustLink = @($rustLibrary, '-lkernel32', '-lntdll', '-luserenv', '-lws2_32', '-ldbghelp')
    if ($TestEpicReturn) {
        Invoke-RuntimeTestCommand cargo.exe (@('build', '--bins', '--example', 'epic_return_test') + $cargoArgs)
        Copy-Item 'lunaria-source/target/x86_64-pc-windows-gnu/release/lunaria-epic-return.exe' $output
        $receiver = Join-Path $output 'return.exe'
        Copy-Item 'lunaria-source/target/x86_64-pc-windows-gnu/release/examples/epic_return_test.exe' $receiver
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
    Invoke-RuntimeTestCommand gcc.exe ($flags + @('-c', 'lunaria-source/src/lunaria_windows.c', '-o', $hostObject))
    foreach ($name in @('file_identity', 'random_fd', 'socket_options', 'poll', 'timezone',
                         'audio_clock', 'resident', 'gamepad')) {
        $source = "lunaria-source/test/sideswipe_${name}_test"
        $exe = Join-Path $output "$name.exe"
        if (Test-Path -LiteralPath "$source.cpp") {
            $testFlags = @()
            if ($name -in @('audio_clock', 'socket_options')) {
                $testFlags += $rustLink
            }
            if ($name -eq 'gamepad' -and (Test-Path -LiteralPath "$sdl/bin/SDL3.dll")) {
                $testFlags = @('-DLUNARIA_SDL_GAMEPADS', "-I$sdl/include", "-L$sdl/lib", '-lSDL3')
            }
            Invoke-RuntimeTestCommand g++.exe ($flags + @('-std=c++20', "$source.cpp", '-o', $exe, '-lws2_32') + $testFlags)
        } else {
            Invoke-RuntimeTestCommand gcc.exe ($flags + @("$source.c", $hostObject, '-o', $exe) + $rustLink + $libraries)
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
