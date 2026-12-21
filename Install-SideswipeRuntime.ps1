$ErrorActionPreference = 'Stop'
$runtime = Join-Path $PSScriptRoot 'lunaria/lunaria-2026-12-12-windows-x86_64'
$pthread = Join-Path $runtime 'libwinpthread-1.dll'
$backup = "$pthread.original"
$files = [ordered]@{
    'msys64/ucrt64/bin/libwinpthread-1.dll' = 'libwinpthread-1.dll'
    '.deps/SDL3-3.4.22/x86_64-w64-mingw32/bin/SDL3.dll' = 'SDL3.dll'
    '.deps/SDL3-3.4.22/LICENSE.txt' = 'licenses/SDL3.txt'
    'astc-encoder/build-runtime/Source/libastcdec-sse4.1-shared.dll' = 'libastcdec-sse4.1-shared.dll'
    'lunaria-source/lunaria.exe' = 'lunaria-sideswipe.exe'
    'lunaria-source/lunaria-epic-return.exe' = 'lunaria-epic-return.exe'
    'assets/desktop-logo.png' = 'runtime/desktop-logo.png'
    'assets/loading-car.png' = 'runtime/loading-car.png'
    'assets/loading-track.png' = 'runtime/loading-track.png'
}

foreach ($relativePath in $files.Keys) {
    $source = Join-Path $PSScriptRoot $relativePath
    if (-not (Test-Path -LiteralPath $source -PathType Leaf)) {
        throw "Falta el archivo de compilación $source."
    }
}
if (-not (Test-Path -LiteralPath $runtime -PathType Container)) {
    throw "Falta el directorio de Lunaria $runtime."
}
if (Get-Process -Name lunaria-sideswipe -ErrorAction SilentlyContinue) {
    throw 'Cierra Sideswipe antes de actualizar su runtime.'
}

if ((Test-Path -LiteralPath $pthread -PathType Leaf) -and
    -not (Test-Path -LiteralPath $backup -PathType Leaf)) {
    Copy-Item -LiteralPath $pthread -Destination $backup
}
foreach ($relativePath in $files.Keys) {
    $source = Join-Path $PSScriptRoot $relativePath
    $destination = Join-Path $runtime $files[$relativePath]
    Copy-Item -LiteralPath $source -Destination $destination -Force
}
