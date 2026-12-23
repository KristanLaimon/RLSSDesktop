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
    $env:MSYSTEM = 'UCRT64'
    & (Join-Path $msys2Root 'usr/bin/bash.exe') ./scripts/build-lunaria.sh @buildArgs
    if ($LASTEXITCODE -ne 0) { throw "No se pudo compilar dependencias ($LASTEXITCODE)." }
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
    $imports = & (Join-Path $toolchainBin 'objdump.exe') -p $lunariaExe |
        Select-String -Pattern '^\s*DLL Name:\s+SDL3\.dll\s*$' -Quiet
    if ($LASTEXITCODE -ne 0 -or -not $imports) {
        throw 'Lunaria debe estar compilado con SDL3 para crear el portable.'
    }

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
        Set-Content -LiteralPath $iconScript -Value '1 ICON "assets/app-icon.ico"' -Encoding Ascii
        & (Join-Path $toolchainBin 'windres.exe') --input-format=rc --output-format=coff --input $iconScript --output $iconObject
        if ($LASTEXITCODE -ne 0) { throw "No se pudo compilar el icono de RLSSDesk ($LASTEXITCODE)." }
        Write-Host "Building RLSSDesk $launcherVersion"
        & go build -trimpath -ldflags "-H=windowsgui -X=main.launcherVersion=$launcherVersion" -o dist/RLSSDesk.exe ./cmd/sideswipe
        if ($LASTEXITCODE -ne 0) { throw "No se pudo compilar RLSSDesk ($LASTEXITCODE)." }
    } finally {
        Remove-Item -LiteralPath $iconScript
        if (Test-Path -LiteralPath $iconObject) {
            Remove-Item -LiteralPath $iconObject
        }
    }
    [void](New-Item -ItemType Directory -Path dist/mods -Force)
    if (-not (Test-Path -LiteralPath 'dist/mods/stats.lua')) {
        if (Test-Path -LiteralPath 'dist/mods/fps.lua' -PathType Leaf) {
            Move-Item -LiteralPath 'dist/mods/fps.lua' -Destination 'dist/mods/stats.lua'
        } else {
            Copy-Item -LiteralPath 'mods/stats.lua' -Destination 'dist/mods/stats.lua'
        }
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
        }
    }
    Get-Item -LiteralPath dist/RLSSDesk.exe
} finally {
    Pop-Location
}
