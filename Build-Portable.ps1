param(
    [string]$Runtime = 'lunaria/lunaria-2026-12-12-windows-x86_64',
    [switch]$SkipLunariaBuild
)

$ErrorActionPreference = 'Stop'
Push-Location -LiteralPath $PSScriptRoot
try {
    $runtimeRoot = (Resolve-Path -LiteralPath $Runtime).Path
    $toolchain = Join-Path $PSScriptRoot 'msys64/ucrt64'
    $toolchainBin = Join-Path $toolchain 'bin'
    if (-not $SkipLunariaBuild) {
        $env:MSYSTEM = 'UCRT64'
        & ./msys64/usr/bin/bash.exe ./build-lunaria.sh
        if ($LASTEXITCODE -ne 0) { throw "No se pudo compilar Lunaria ($LASTEXITCODE)." }
    }

    $framework = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319'
    $winMetadata = Join-Path $env:SystemRoot 'System32\WinMetadata'
    $menuReferences = @('Foundation', 'Globalization', 'Graphics', 'Media', 'Storage') | ForEach-Object {
        '/reference:' + (Join-Path $winMetadata "Windows.$_.winmd")
    }
    $menuReferences += @('System.Runtime.dll', 'System.Runtime.WindowsRuntime.dll') | ForEach-Object {
        '/reference:' + (Join-Path $framework $_)
    }
    [void](New-Item -ItemType Directory -Path .deps -Force)
    $menuReader = Join-Path $PSScriptRoot '.deps\lunaria-rlssdesk-menu.exe'
    $menuSource = Join-Path $PSScriptRoot 'lunaria-source\src\rlssdesk_menu_windows.cs'
    & (Join-Path $framework 'csc.exe') /nologo /target:exe /platform:x64 /optimize+ /codepage:65001 `
        "/out:$menuReader" @menuReferences $menuSource
    if ($LASTEXITCODE -ne 0) { throw "No se pudo compilar el lector de pantallas de Lunaria ($LASTEXITCODE)." }

    Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
    $payload = Join-Path $PSScriptRoot 'cmd/sideswipe/payload/runtime.zip'
    $portableFiles = [ordered]@{
        'lunaria-sideswipe.exe' = 'lunaria-source/lunaria.exe'
        'lunaria-epic-return.exe' = 'lunaria-source/lunaria-epic-return.exe'
        'lunaria-rlssdesk-menu.exe' = $menuReader
        'cert.pem' = (Join-Path $toolchain 'etc/ssl/cert.pem')
        'licenses/Lunaria.txt' = 'lunaria-source/LICENSE'
        'licenses/ASTC.txt' = 'astc-encoder/LICENSE.txt'
        'licenses/simplewebp.txt' = 'lunaria-source/LICENSE.simplewebp'
        'runtime/openh264.dll' = (Join-Path $runtimeRoot 'runtime/openh264.dll')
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
    $env:CC = Join-Path $toolchainBin 'gcc.exe'
    $env:PATH = "$toolchainBin;$env:PATH"
    $env:GOCACHE = Join-Path $PSScriptRoot '.deps/go-cache'
    $env:GOMODCACHE = Join-Path $PSScriptRoot '.deps/go-mod'
    [void](New-Item -ItemType Directory -Path dist -Force)
    & go build -trimpath -ldflags '-H=windowsgui' -o dist/RLSSDesk.exe ./cmd/sideswipe
    if ($LASTEXITCODE -ne 0) { throw "No se pudo compilar RLSSDesk ($LASTEXITCODE)." }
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
