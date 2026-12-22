param(
    [string]$Runtime = 'lunaria/lunaria-2026-12-12-windows-x86_64',
    [switch]$SkipLunariaBuild
)

$ErrorActionPreference = 'Stop'
Push-Location -LiteralPath $PSScriptRoot
try {
    $metadata = Get-Content -LiteralPath 'METADATA.json' -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($metadata.version -isnot [string] -or $metadata.version -notmatch '\A[A-Za-z0-9][A-Za-z0-9.+-]*\z') {
        throw 'METADATA.json debe contener una version valida.'
    }
    $branchName = & git branch --show-current
    if ($LASTEXITCODE -ne 0) { throw 'No se pudo obtener la rama de Git.' }
    if (-not $branchName) { $branchName = 'detached' }
    $commitID = & git rev-parse --short HEAD
    if ($LASTEXITCODE -ne 0 -or -not $commitID) { throw 'No se pudo obtener el commit de Git.' }
    $launcherVersion = "$($metadata.version)-$branchName-$commitID"

    $runtimeRoot = (Resolve-Path -LiteralPath $Runtime).Path
    $toolchain = Join-Path $PSScriptRoot 'msys64/ucrt64'
    $toolchainBin = Join-Path $toolchain 'bin'
    $sdlVersion = '3.4.22'
    $sdlRoot = Join-Path $PSScriptRoot ".deps/SDL3-$sdlVersion"
    $sdlPlatform = Join-Path $sdlRoot 'x86_64-w64-mingw32'
    $sdlDLL = Join-Path $sdlPlatform 'bin/SDL3.dll'
    if (-not (Test-Path -LiteralPath $sdlDLL -PathType Leaf)) {
        [void](New-Item -ItemType Directory -Path '.deps' -Force)
        $sdlAsset = "SDL3-devel-$sdlVersion-mingw.zip"
        $sdlURL = "https://github.com/libsdl-org/SDL/releases/download/release-$sdlVersion/$sdlAsset"
        $archive = Join-Path $PSScriptRoot ".deps/$sdlAsset"
        if (-not (Test-Path -LiteralPath $archive -PathType Leaf)) {
            Invoke-WebRequest -UseBasicParsing $sdlURL -OutFile $archive
        }
        $expectedHash = '18ae5d4d6fd5ee3d2f1b1333d317f849a3e0ac4dc1c607e2d8adc20a652ad24f'
        if ((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -ne $expectedHash) {
            throw "El SHA-256 del paquete SDL3 no coincide: $archive"
        }
        Expand-Archive -LiteralPath $archive -DestinationPath '.deps' -Force
    }
    if (-not $SkipLunariaBuild) {
        $env:MSYSTEM = 'UCRT64'
        & ./msys64/usr/bin/bash.exe ./build-lunaria.sh
        if ($LASTEXITCODE -ne 0) { throw "No se pudo compilar Lunaria ($LASTEXITCODE)." }
    }
    $imports = & (Join-Path $toolchainBin 'objdump.exe') -p 'lunaria-source/lunaria.exe' |
        Select-String -Pattern '^\s*DLL Name:\s+SDL3\.dll\s*$' -Quiet
    if ($LASTEXITCODE -ne 0 -or -not $imports) {
        throw 'Lunaria debe estar compilado con SDL3 para crear el portable.'
    }

    Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
    $payload = Join-Path $PSScriptRoot 'cmd/sideswipe/payload/runtime.zip'
    $portableFiles = [ordered]@{
        'lunaria-sideswipe.exe' = 'lunaria-source/lunaria.exe'
        'lunaria-epic-return.exe' = 'lunaria-source/lunaria-epic-return.exe'
        'cert.pem' = (Join-Path $toolchain 'etc/ssl/cert.pem')
        'licenses/Lunaria.txt' = 'lunaria-source/LICENSE'
        'licenses/windows-rs.txt' = 'lunaria-source/LICENSE.windows-rs'
        'licenses/musl.txt' = 'lunaria-source/src/lib/musl/COPYRIGHT'
        'licenses/ASTC.txt' = 'astc-encoder/LICENSE.txt'
        'libastcdec-sse4.1-shared.dll' = 'astc-encoder/build-runtime/Source/libastcdec-sse4.1-shared.dll'
        'licenses/simplewebp.txt' = 'lunaria-source/LICENSE.simplewebp'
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
    $env:GOCACHE = Join-Path $PSScriptRoot '.deps/go-cache'
    $env:GOMODCACHE = Join-Path $PSScriptRoot '.deps/go-mod'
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
