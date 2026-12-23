[CmdletBinding(PositionalBinding = $false)]
param(
    [string]$Runtime = 'requirements/lunaria-optional-build',
    [Alias('build-lunaria')]
    [switch]$BuildLunaria,
    [Alias('build-sdl3')]
    [switch]$BuildSdl3,
    [Alias('build-astc-encoder')]
    [switch]$BuildAstcEncoder,
    [Parameter(ValueFromRemainingArguments = $true)]
    [string[]]$ExtraArgs
)

$ErrorActionPreference = 'Stop'

foreach ($arg in $ExtraArgs) {
    switch ($arg) {
        '--build-lunaria' { $BuildLunaria = $true }
        '--build-sdl3' { $BuildSdl3 = $true }
        '--build-astc-encoder' { $BuildAstcEncoder = $true }
        default { throw "Argumento desconocido: $arg" }
    }
}

function Format-Elapsed {
    param([TimeSpan]$Elapsed)
    if ($Elapsed.TotalHours -ge 1) {
        return $Elapsed.ToString('hh\:mm\:ss\.ff')
    }
    return $Elapsed.ToString('mm\:ss\.ff')
}

function Format-Size {
    param([long]$Bytes)
    if ($Bytes -ge 1MB) { return ('{0:0.0} MB' -f ($Bytes / 1MB)) }
    if ($Bytes -ge 1KB) { return ('{0:0.0} KB' -f ($Bytes / 1KB)) }
    return "$Bytes B"
}

function Write-Section {
    param(
        [int]$Step,
        [int]$Total,
        [string]$Title
    )
    Write-Host ''
    Write-Host ("  [{0}/{1}] {2}" -f $Step, $Total, $Title) -ForegroundColor Cyan
    Write-Host ('  ' + ('-' * 56)) -ForegroundColor DarkCyan
}

function Write-StatusLine {
    param(
        [string]$Label,
        [string]$Value,
        [ConsoleColor]$ValueColor = [ConsoleColor]::Gray,
        [ConsoleColor]$LabelColor = [ConsoleColor]::DarkGray
    )
    Write-Host ("  {0,-18}" -f $Label) -ForegroundColor $LabelColor -NoNewline
    Write-Host $Value -ForegroundColor $ValueColor
}

$totalTimer = [Diagnostics.Stopwatch]::StartNew()

Push-Location -LiteralPath $PSScriptRoot
try {
    $msys2Root = if ($env:MSYS2_ROOT) { $env:MSYS2_ROOT } else { 'C:\msys64' }
    if (-not (Test-Path -LiteralPath (Join-Path $msys2Root 'usr/bin/bash.exe') -PathType Leaf)) {
        throw "No se encontró MSYS2 en '$msys2Root'. Instálalo o define la variable MSYS2_ROOT."
    }
    $msys2Root = (Resolve-Path -LiteralPath $msys2Root).Path
    $metadata = Get-Content -LiteralPath 'src/version.json' -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($metadata.version -isnot [string] -or $metadata.version -notmatch '\A[A-Za-z0-9][A-Za-z0-9.+-]*\z') {
        throw 'src/version.json debe contener una version valida.'
    }
    $branchName = & git branch --show-current
    if ($LASTEXITCODE -ne 0) { throw 'No se pudo obtener la rama de Git.' }
    if (-not $branchName) { $branchName = 'detached' }
    $commitID = & git rev-parse --short HEAD
    if ($LASTEXITCODE -ne 0 -or -not $commitID) { throw 'No se pudo obtener el commit de Git.' }
    $launcherVersion = "$($metadata.version)-$branchName-$commitID"

    Write-Host ''
    Write-Host '  RLSSDesk build' -ForegroundColor White
    Write-StatusLine -Label 'Version' -Value $launcherVersion -ValueColor White
    Write-StatusLine -Label 'Toolchain' -Value $msys2Root -ValueColor Gray
    $forcedRebuilds = @()
    if ($BuildAstcEncoder) { $forcedRebuilds += 'astc-encoder' }
    if ($BuildSdl3) { $forcedRebuilds += 'sdl3' }
    if ($BuildLunaria) { $forcedRebuilds += 'lunaria' }
    if ($forcedRebuilds.Count -gt 0) {
        Write-StatusLine -Label 'Forced rebuilds' -Value ($forcedRebuilds -join ', ') -ValueColor Magenta
    }

    $runtimeRoot = (Resolve-Path -LiteralPath $Runtime).Path
    $toolchain = Join-Path $msys2Root 'ucrt64'
    $toolchainBin = Join-Path $toolchain 'bin'
    $sdlRoot = Join-Path $PSScriptRoot 'src/dependencies/sdl3'
    $sdlPrefix = Join-Path $PSScriptRoot '.cache/sdl3/prefix'
    $sdlDLL = Join-Path $sdlPrefix 'bin/SDL3.dll'
    $lunariaOut = Join-Path $PSScriptRoot '.cache/lunaria'
    $lunariaExe = Join-Path $lunariaOut 'lunaria.exe'
    $lunariaEpicReturnExe = Join-Path $lunariaOut 'lunaria-epic-return.exe'
    $astcBuild = Join-Path $PSScriptRoot '.cache/astc-encoder/build-runtime'
    $astcSharedDLL = Join-Path $astcBuild 'Source/libastcdec-sse4.1-shared.dll'
    [void](New-Item -ItemType Directory -Path '.cache' -Force)
    if (-not (Test-Path -LiteralPath 'src/dependencies/astc-encoder/Source' -PathType Container)) {
        throw 'Falta la dependencia astc-encoder. Ejecuta: git submodule update --init --recursive'
    }
    if (-not (Test-Path -LiteralPath 'src/dependencies/sdl3/CMakeLists.txt' -PathType Leaf)) {
        throw 'Falta la dependencia sdl3. Ejecuta: git submodule update --init --recursive'
    }
    $buildArgs = @()
    if ($BuildLunaria) { $buildArgs += '--build-lunaria' }
    if ($BuildSdl3) { $buildArgs += '--build-sdl3' }
    if ($BuildAstcEncoder) { $buildArgs += '--build-astc-encoder' }

    Write-Section -Step 1 -Total 4 -Title 'Dependencies'
    $dependencies = @(
        [pscustomobject]@{
            Name = 'astc-encoder'
            Force = $BuildAstcEncoder
            Artifacts = @(
                (Join-Path $astcBuild 'Source/libastcdec-none-static.a'),
                $astcSharedDLL
            )
            Status = ''
        },
        [pscustomobject]@{
            Name = 'sdl3'
            Force = $BuildSdl3
            Artifacts = @(
                $sdlDLL,
                (Join-Path $sdlPrefix 'lib/libSDL3.dll.a')
            )
            Status = ''
        },
        [pscustomobject]@{
            Name = 'lunaria'
            Force = $BuildLunaria
            Artifacts = @($lunariaExe, $lunariaEpicReturnExe)
            Status = ''
        }
    )
    foreach ($dep in $dependencies) {
        $missing = @($dep.Artifacts | Where-Object { -not (Test-Path -LiteralPath $_ -PathType Leaf) })
        if ($dep.Force) {
            $dep.Status = 'REBUILD'
        } elseif ($missing.Count -eq 0) {
            $dep.Status = 'CACHED'
        } else {
            $dep.Status = 'MISSING'
        }
        Write-Host ("  {0,-15}" -f $dep.Name) -ForegroundColor White -NoNewline
        switch ($dep.Status) {
            'CACHED' {
                Write-Host ' CACHED ' -ForegroundColor Green -NoNewline
                Write-Host '  cache ready, skipping build' -ForegroundColor DarkGray
            }
            'MISSING' {
                Write-Host ' MISSING' -ForegroundColor Yellow -NoNewline
                Write-Host '  will compile now' -ForegroundColor DarkGray
            }
            'REBUILD' {
                Write-Host ' REBUILD' -ForegroundColor Magenta -NoNewline
                Write-Host '  forced by CLI flag' -ForegroundColor DarkGray
            }
        }
    }

    $env:MSYSTEM = 'UCRT64'
    $bashPath = Join-Path $msys2Root 'usr/bin/bash.exe'
    $previousSwipeEvents = $env:SWIPE_EVENTS
    $env:SWIPE_EVENTS = '1'
    $depsTimer = [Diagnostics.Stopwatch]::StartNew()
    $depStarts = @{}
    $depsExitCode = 0
    try {
        & $bashPath ./scripts/build-lunaria.sh @buildArgs | ForEach-Object {
            $line = [string]$_
            if ($line.StartsWith('@@SWIPE@@|')) {
                $parts = $line -split '\|'
                if ($parts.Count -ge 4 -and $parts[1] -eq 'dep') {
                    $depName = $parts[2]
                    $stage = $parts[3]
                    if (-not $depStarts.ContainsKey($depName)) {
                        $depStarts[$depName] = $depsTimer.Elapsed
                    }
                    switch ($stage) {
                        'clean' {
                            Write-Host ("  [{0}] cleaning previous artifacts..." -f $depName) -ForegroundColor DarkYellow
                        }
                        'config' {
                            Write-Host ("  [{0}] configuring with CMake..." -f $depName) -ForegroundColor DarkCyan
                        }
                        'build' {
                            Write-Host ("  [{0}] compiling..." -f $depName) -ForegroundColor Cyan
                        }
                        'install' {
                            Write-Host ("  [{0}] installing..." -f $depName) -ForegroundColor Cyan
                        }
                        'compile' {
                            Write-Host ("  [{0}] compiling epic-return helper..." -f $depName) -ForegroundColor Cyan
                        }
                        'done' {
                            $elapsed = $depsTimer.Elapsed - $depStarts[$depName]
                            Write-Host ("  [{0}] done in {1}" -f $depName, (Format-Elapsed $elapsed)) -ForegroundColor Green
                        }
                        default {
                            Write-Host ("  [{0}] {1}" -f $depName, $stage) -ForegroundColor Cyan
                        }
                    }
                }
            } elseif (-not [string]::IsNullOrWhiteSpace($line)) {
                if ($line -match '(?i)\berror\b') {
                    Write-Host ("  " + $line) -ForegroundColor Red
                } elseif ($line -match '(?i)\bwarning\b') {
                    Write-Host ("  " + $line) -ForegroundColor Yellow
                } else {
                    Write-Host ("  " + $line) -ForegroundColor DarkGray
                }
            }
        }
        $depsExitCode = $LASTEXITCODE
    } finally {
        $depsTimer.Stop()
        if ($null -eq $previousSwipeEvents) {
            Remove-Item Env:\SWIPE_EVENTS -ErrorAction SilentlyContinue
        } else {
            $env:SWIPE_EVENTS = $previousSwipeEvents
        }
    }
    if ($depsExitCode -ne 0) { throw "No se pudo compilar dependencias ($depsExitCode)." }
    Write-Host ("  Dependencies phase finished in {0}" -f (Format-Elapsed $depsTimer.Elapsed)) -ForegroundColor Green

    if (-not (Test-Path -LiteralPath $sdlDLL -PathType Leaf)) {
        throw 'Falta SDL3 compilado. Ejecuta ./build.ps1 --build-sdl3.'
    }
    if (-not (Test-Path -LiteralPath $lunariaExe -PathType Leaf) -or
        -not (Test-Path -LiteralPath $lunariaEpicReturnExe -PathType Leaf)) {
        throw 'Falta Lunaria compilado. Ejecuta ./build.ps1 --build-lunaria.'
    }
    if (-not (Test-Path -LiteralPath $astcSharedDLL -PathType Leaf)) {
        throw 'Falta ASTC compilado. Ejecuta ./build.ps1 --build-astc-encoder.'
    }
    Write-Host '  Verifying Lunaria SDL3 linkage...' -ForegroundColor DarkGray
    $imports = & (Join-Path $toolchainBin 'objdump.exe') -p $lunariaExe |
        Select-String -Pattern '^\s*DLL Name:\s+SDL3\.dll\s*$' -Quiet
    if ($LASTEXITCODE -ne 0 -or -not $imports) {
        throw 'Lunaria debe estar compilado con SDL3 para crear el portable.'
    }

    Write-Section -Step 2 -Total 4 -Title 'Packaging payload'
    $payloadTimer = [Diagnostics.Stopwatch]::StartNew()
    Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
    $payload = Join-Path $PSScriptRoot 'cmd/sideswipe/payload/runtime.zip'
    $portableFiles = [ordered]@{
        'lunaria-sideswipe.exe' = $lunariaExe
        'lunaria-epic-return.exe' = $lunariaEpicReturnExe
        'cert.pem' = (Join-Path $toolchain 'etc/ssl/cert.pem')
        'licenses/Lunaria.txt' = 'src/LICENSE'
        'licenses/ASTC.txt' = 'src/dependencies/astc-encoder/LICENSE.txt'
        'libastcdec-sse4.1-shared.dll' = $astcSharedDLL
        'licenses/simplewebp.txt' = 'src/LICENSE.simplewebp'
        'SDL3.dll' = $sdlDLL
        'runtime/openh264.dll' = (Join-Path $runtimeRoot 'runtime/openh264.dll')
        'runtime/desktop-logo.png' = 'assets/desktop-logo.png'
        'runtime/loading-car.png' = 'assets/loading-car.png'
        'runtime/loading-track.png' = 'assets/loading-track.png'
    }
    $runtimeDLLs = @(
        'glfw3.dll', 'libcrypto-4-x64.dll', 'libEGL.dll', 'libGLESv2.dll',
        'libssl-4-x64.dll', 'libz-1.dll', 'zlib1.dll'
    )
    foreach ($dll in $runtimeDLLs) {
        $portableFiles[$dll] = Join-Path $runtimeRoot $dll
    }
    $ucrtDLLs = @(
        'libwinpthread-1.dll', 'libgcc_s_seh-1.dll', 'libstdc++-6.dll',
        'libsystre-0.dll', 'libtre-5.dll', 'libintl-8.dll', 'libiconv-2.dll'
    )
    foreach ($dll in $ucrtDLLs) {
        $portableFiles[$dll] = Join-Path $toolchainBin $dll
    }
    foreach ($name in @('libc-pure.so', 'liblunaria_guest.so', 'libm.so', 'libz.so')) {
        $relative = "syslib-arm64/$name"
        $portableFiles[$relative] = Join-Path $runtimeRoot $relative
    }
    foreach ($folder in @('runtime/framework-res', 'licenses')) {
        $sourceDir = Join-Path $runtimeRoot $folder
        foreach ($file in Get-ChildItem -LiteralPath $sourceDir -File -Recurse) {
            if ($file.Extension -in @('.apk', '.apks', '.apkm', '.xapk', '.aab', '.obb')) {
                throw "El runtime contiene un archivo de aplicación Android: $($file.FullName)"
            }
            $relative = $file.FullName.Substring($runtimeRoot.Length + 1).Replace('\', '/')
            $portableFiles[$relative] = $file.FullName
        }
    }
    $portableFiles['licenses/SDL3.txt'] = Join-Path $sdlRoot 'LICENSE.txt'

    Write-Host ("  Collecting {0} files for runtime.zip..." -f $portableFiles.Count) -ForegroundColor Gray
    Write-Host '  Compressing payload...' -ForegroundColor DarkGray
    $temporaryPayload = Join-Path (Split-Path -Parent $payload) ('.runtime-' + [guid]::NewGuid() + '.tmp')
    try {
        $stream = [IO.File]::Create($temporaryPayload)
        try {
            $zip = [IO.Compression.ZipArchive]::new($stream, [IO.Compression.ZipArchiveMode]::Create)
            try {
                foreach ($relative in $portableFiles.Keys) {
                    $source = (Resolve-Path -LiteralPath $portableFiles[$relative]).Path
                    [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
                        $zip, $source, $relative, [IO.Compression.CompressionLevel]::Optimal)
                }
            } finally {
                $zip.Dispose()
            }
        } finally {
            $stream.Dispose()
        }
        Move-Item -LiteralPath $temporaryPayload -Destination $payload -Force
    } finally {
        if (Test-Path -LiteralPath $temporaryPayload) {
            Remove-Item -LiteralPath $temporaryPayload
        }
    }
    $payloadTimer.Stop()
    $payloadInfo = Get-Item -LiteralPath $payload
    Write-Host ("  runtime.zip ready ({0}) in {1}" -f (Format-Size $payloadInfo.Length), (Format-Elapsed $payloadTimer.Elapsed)) -ForegroundColor Green

    Write-Section -Step 3 -Total 4 -Title 'Compiling launcher'
    $launcherTimer = [Diagnostics.Stopwatch]::StartNew()
    $env:CGO_ENABLED = '1'
    $env:GOOS = 'windows'
    $env:GOARCH = 'amd64'
    $env:GOAMD64 = 'v1'
    $env:CC = Join-Path $toolchainBin 'gcc.exe'
    $env:PATH = "$toolchainBin;$env:PATH"
    $env:GOCACHE = Join-Path $PSScriptRoot '.cache/go-cache'
    $env:GOMODCACHE = Join-Path $PSScriptRoot '.cache/go-mod'
    [void](New-Item -ItemType Directory -Path dist -Force)
    $iconScript = [IO.Path]::GetTempFileName()
    $iconObject = Join-Path $PSScriptRoot "cmd/sideswipe/rlssdeskicon$([guid]::NewGuid().ToString('N'))_windows_amd64.syso"
    try {
        Write-Host '  Compiling icon resource...' -ForegroundColor DarkGray
        Set-Content -LiteralPath $iconScript -Value '1 ICON "assets/app-icon.ico"' -Encoding Ascii
        & (Join-Path $toolchainBin 'windres.exe') --input-format=rc --output-format=coff --input $iconScript --output $iconObject
        if ($LASTEXITCODE -ne 0) { throw "No se pudo compilar el icono de RLSSDesk ($LASTEXITCODE)." }
        Write-Host "  Building RLSSDesk $launcherVersion ..." -ForegroundColor Cyan
        & go build -trimpath -ldflags "-H=windowsgui -X=main.launcherVersion=$launcherVersion" -o dist/RLSSDesk.exe ./cmd/sideswipe
        if ($LASTEXITCODE -ne 0) { throw "No se pudo compilar RLSSDesk ($LASTEXITCODE)." }
    } finally {
        Remove-Item -LiteralPath $iconScript
        if (Test-Path -LiteralPath $iconObject) {
            Remove-Item -LiteralPath $iconObject
        }
    }
    $launcherTimer.Stop()
    $launcherInfo = Get-Item -LiteralPath dist/RLSSDesk.exe
    Write-Host ("  RLSSDesk.exe built ({0}) in {1}" -f (Format-Size $launcherInfo.Length), (Format-Elapsed $launcherTimer.Elapsed)) -ForegroundColor Green

    Write-Section -Step 4 -Total 4 -Title 'Preparing mods'
    [void](New-Item -ItemType Directory -Path dist/mods -Force)
    $modActions = 0
    if (-not (Test-Path -LiteralPath 'dist/mods/stats.lua')) {
        if (Test-Path -LiteralPath 'dist/mods/fps.lua' -PathType Leaf) {
            Move-Item -LiteralPath 'dist/mods/fps.lua' -Destination 'dist/mods/stats.lua'
            Write-Host '  Migrated mods/fps.lua -> mods/stats.lua' -ForegroundColor Gray
        } else {
            Copy-Item -LiteralPath 'mods/stats.lua' -Destination 'dist/mods/stats.lua'
            Write-Host '  Copied mods/stats.lua' -ForegroundColor Gray
        }
        $modActions++
    }
    # Remove only unchanged copies of the examples from previous builds.
    $legacyMods = @{
        'fps.lua' = '7e3ae3591bc9283533179c857a25c0194dcb5371322dc2e849e3ec8f27cceebb'
        'unlock_fps.lua' = '0c22d547b9ed719f4fd291b7c7fe957399fd1b77d1c5d183860e1741c2600d98'
        'discord_presence.lua' = 'dc6eb2cadf567997194cfc50c46f7e5f657907ab956a181c1dec2b26947928e8'
    }
    foreach ($mod in $legacyMods.Keys) {
        $installed = Join-Path 'dist/mods' $mod
        if ((Test-Path -LiteralPath $installed -PathType Leaf) -and
            (Get-FileHash -LiteralPath $installed).Hash -eq $legacyMods[$mod]) {
            Remove-Item -LiteralPath $installed
            Write-Host ("  Removed legacy mod: {0}" -f $mod) -ForegroundColor DarkGray
            $modActions++
        }
    }
    if ($modActions -eq 0) {
        Write-Host '  Mods are already up to date' -ForegroundColor DarkGray
    }

    $totalTimer.Stop()
    Write-Host ''
    Write-Host ('  ' + ('=' * 56)) -ForegroundColor DarkCyan
    Write-Host '  Build completed successfully' -ForegroundColor Green
    Write-StatusLine -Label 'Total time' -Value (Format-Elapsed $totalTimer.Elapsed) -ValueColor White
    $breakdown = @(
        ('dependencies ' + (Format-Elapsed $depsTimer.Elapsed)),
        ('payload ' + (Format-Elapsed $payloadTimer.Elapsed)),
        ('launcher ' + (Format-Elapsed $launcherTimer.Elapsed))
    )
    Write-StatusLine -Label 'Breakdown' -Value ($breakdown -join ' | ') -ValueColor DarkGray
    Write-Host ('  ' + ('=' * 56)) -ForegroundColor DarkCyan
    Get-Item -LiteralPath dist/RLSSDesk.exe
} catch {
    if ($totalTimer.IsRunning) { $totalTimer.Stop() }
    Write-Host ''
    Write-Host ("  Build failed after {0}" -f (Format-Elapsed $totalTimer.Elapsed)) -ForegroundColor Red
    throw
} finally {
    Pop-Location
}
