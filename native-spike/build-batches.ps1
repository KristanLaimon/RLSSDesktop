param(
    [Parameter(Mandatory=$true)][string]$So,
    [int]$Start = 0,
    [int]$Count = 1000,
    [int]$ChunkSize = 250,
    [string]$OutDir = "",
    [string]$Zig = "",
    [switch]$Link,
    [string]$ExeOut = ""
)
$ErrorActionPreference = "Stop"
$spike = Split-Path -Parent $MyInvocation.MyCommand.Path
if (-not $OutDir) { $OutDir = Join-Path $spike "chunks" }
if (-not (Test-Path $So)) { throw "no existe $So" }

# Aviso de recursos: ~6.8 KB de C por funcion (medido en el lote de 1000)
$estMb = [math]::Round($Count * 0.00685, 1)
if ($Count -gt 5000) {
    Write-Host "AVISO: $Count funciones ~ $estMb MB de C generado; compilar por tandas en PCs flojas."
}

$armscan = Join-Path $spike "ArmScan6.exe"
if (-not (Test-Path $armscan)) {
    $src = Join-Path $spike "ArmScan6.cs"
    $csc = Join-Path $env:WINDIR "Microsoft.NET\Framework64\v4.0.30319\csc.exe"
    & $csc /nologo /optimize+ "/out:$armscan" "$src" | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "fallo compilando ArmScan6.cs" }
}

New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
Get-ChildItem $OutDir -Filter "chunk_*.c" -ErrorAction SilentlyContinue | Remove-Item -Force

$env:FDE = "1"; $env:REAL = "1"; $env:SPLIT = "$ChunkSize"; $env:SKIP = "$Start"; $env:COUNT = "$Count"; $env:OUTDIR = $OutDir
try {
    $out = & $armscan $So (Join-Path $OutDir "unused.c") 10
    $out | Where-Object { $_ -match "ACEPTADAS|OUTDIR" } | ForEach-Object { Write-Host $_ }
} finally {
    Remove-Item Env:FDE,Env:REAL,Env:SPLIT,Env:SKIP,Env:COUNT,Env:OUTDIR -ErrorAction SilentlyContinue
}

$chunks = Get-ChildItem $OutDir -Filter "chunk_*.c" | Sort-Object Name
$bytes = ($chunks | Measure-Object Length -Sum).Sum
Write-Host ("chunks={0} bytes={1}" -f $chunks.Count, $bytes)

if ($Link) {
    if (-not $Zig) {
        if ($env:ZIG) { $Zig = $env:ZIG }
        else {
            $cand = Join-Path $env:TEMP "opencode\zig\zig-x86_64-windows-0.17.1\zig.exe"
            if (Test-Path $cand) { $Zig = $cand } else { $Zig = "zig" }
        }
    }
    if (-not $ExeOut) { $ExeOut = Join-Path $OutDir "split.exe" }
    $zargs = @("-target", "x86_64-windows-gnu", "-O0", "-w", "-I", $spike)
    $zargs += ($chunks | ForEach-Object { $_.FullName })
    $zargs += @((Join-Path $spike "rt_host.c"), (Join-Path $spike "rt_mem.c"), (Join-Path $spike "rt_stubs.c"), "-o", $ExeOut)
    & $Zig cc @zargs
    if ($LASTEXITCODE -ne 0) { throw "fallo zig cc" }
    Write-Host "Enlazado: $ExeOut"
}
