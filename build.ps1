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

function Write-Check {
    param(
        [string]$Name,
        [bool]$Passed,
        [string]$Detail
    )
    Write-Host ("  {0,-20}" -f $Name) -ForegroundColor White -NoNewline
    if ($Passed) {
        Write-Host ' OK   ' -ForegroundColor Green -NoNewline
        Write-Host $Detail -ForegroundColor DarkGray
    } else {
        Write-Host ' FAIL ' -ForegroundColor Red -NoNewline
        Write-Host $Detail -ForegroundColor Red
    }
}

function Get-MissingRelativePaths {
    param(
        [string]$Base,
        [string[]]$RelativePaths,
        [switch]$Directory
    )
    $missing = @()
    foreach ($relative in $RelativePaths) {
        $full = Join-Path $Base $relative
        if ($Directory) {
            if (-not (Test-Path -LiteralPath $full -PathType Container)) { $missing += $relative }
        } elseif (-not (Test-Path -LiteralPath $full -PathType Leaf)) {
            $missing += $relative
        }
    }
    return $missing
}

$totalTimer = [Diagnostics.Stopwatch]::StartNew()

Push-Location -LiteralPath $PSScriptRoot
try {
    $prereqTimer = [Diagnostics.Stopwatch]::StartNew()
    Write-Host ''
    Write-Host '  RLSSDesk build' -ForegroundColor White
    Write-Section -Step 1 -Total 5 -Title 'Prerequisites'
    $prereqProblems = New-Object System.Collections.Generic.List[string]

    $msys2Root = if ($env:MSYS2_ROOT) { $env:MSYS2_ROOT } else { 'C:\msys64' }
    $msys2Ready = Test-Path -LiteralPath (Join-Path $msys2Root 'usr/bin/bash.exe') -PathType Leaf
    if ($msys2Ready) {
        $msys2Root = (Resolve-Path -LiteralPath $msys2Root).Path
        Write-Check -Name 'msys2' -Passed $true -Detail $msys2Root
    } else {
        Write-Check -Name 'msys2' -Passed $false -Detail ("not found at {0} (set MSYS2_ROOT)" -f $msys2Root)
        $prereqProblems.Add("MSYS2: usr/bin/bash.exe not found under '$msys2Root'")
    }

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

    $gitCommand = Get-Command git -ErrorAction SilentlyContinue
    if (-not $gitCommand) {
        Write-Check -Name 'git' -Passed $false -Detail 'not found on PATH'
        $prereqProblems.Add('Git: not found on PATH')
    } else {
        $gitVersionLine = & $gitCommand.Source --version
        if ($LASTEXITCODE -ne 0 -or -not $gitVersionLine) {
            Write-Check -Name 'git' -Passed $false -Detail 'git --version failed'
            $prereqProblems.Add('Git: could not run git --version')
        } else {
            Write-Check -Name 'git' -Passed $true -Detail ([string]$gitVersionLine)
        }
    }

    $goModRaw = Get-Content -LiteralPath 'go.mod' -Raw -Encoding UTF8
    $goRequirementMatch = [regex]::Match($goModRaw, '(?m)^go\s+([0-9]+\.[0-9]+(?:\.[0-9]+)?)\s*$')
    if (-not $goRequirementMatch.Success) {
        Write-Check -Name 'go' -Passed $false -Detail 'no go directive found in go.mod'
        $prereqProblems.Add('Go: go.mod has no valid go version directive')
    } else {
        $requiredGoVersion = [version]$goRequirementMatch.Groups[1].Value
        $goCommand = Get-Command go -ErrorAction SilentlyContinue
        if (-not $goCommand) {
            Write-Check -Name 'go' -Passed $false -Detail ("not found on PATH (requires >= {0})" -f $requiredGoVersion)
            $prereqProblems.Add("Go: not found on PATH (requires >= $requiredGoVersion)")
        } else {
            $goVersionLine = & $goCommand.Source version
            $goVersionMatch = [regex]::Match([string]$goVersionLine, 'go(\d+)\.(\d+)(?:\.(\d+))?')
            if ($LASTEXITCODE -ne 0 -or -not $goVersionMatch.Success) {
                Write-Check -Name 'go' -Passed $false -Detail 'could not determine version'
                $prereqProblems.Add('Go: could not parse "go version" output')
            } else {
                $goBuild = if ($goVersionMatch.Groups[3].Success) { [int]$goVersionMatch.Groups[3].Value } else { 0 }
                $goVersion = [version]::new(
                    [int]$goVersionMatch.Groups[1].Value,
                    [int]$goVersionMatch.Groups[2].Value,
                    $goBuild)
                if ($goVersion -lt $requiredGoVersion) {
                    Write-Check -Name 'go' -Passed $false -Detail ("{0} found, requires >= {1}" -f $goVersion, $requiredGoVersion)
                    $prereqProblems.Add("Go: $goVersion found, requires >= $requiredGoVersion")
                } else {
                    Write-Check -Name 'go' -Passed $true -Detail ("{0} (requires >= {1})" -f $goVersion, $requiredGoVersion)
                }
            }
        }
    }

    $minGccMajor = 13
    $maxGccMajor = 16
    $gccPath = Join-Path $toolchainBin 'gcc.exe'
    if (-not (Test-Path -LiteralPath $gccPath -PathType Leaf)) {
        Write-Check -Name 'gcc' -Passed $false -Detail ("missing {0}" -f $gccPath)
        $prereqProblems.Add("GCC: gcc.exe not found under '$toolchainBin'")
    } else {
        $gccVersionLine = & $gccPath -dumpfullversion
        if (-not $gccVersionLine) { $gccVersionLine = & $gccPath -dumpversion }
        $gccVersionMatch = [regex]::Match([string]$gccVersionLine, '(\d+)\.(\d+)(?:\.(\d+))?')
        if ($LASTEXITCODE -ne 0 -or -not $gccVersionMatch.Success) {
            Write-Check -Name 'gcc' -Passed $false -Detail 'could not determine version'
            $prereqProblems.Add('GCC: could not parse gcc version output')
        } else {
            $gccBuild = if ($gccVersionMatch.Groups[3].Success) { [int]$gccVersionMatch.Groups[3].Value } else { 0 }
            $gccVersion = [version]::new(
                [int]$gccVersionMatch.Groups[1].Value,
                [int]$gccVersionMatch.Groups[2].Value,
                $gccBuild)
            $gccMajor = [int]$gccVersionMatch.Groups[1].Value
            if ($gccMajor -lt $minGccMajor -or $gccMajor -gt $maxGccMajor) {
                Write-Check -Name 'gcc' -Passed $false -Detail ("{0} (supported {1}.0 - {2}.x)" -f $gccVersion, $minGccMajor, $maxGccMajor)
                $prereqProblems.Add("GCC: $gccVersion outside supported range $minGccMajor.0 - $maxGccMajor.x")
            } else {
                Write-Check -Name 'gcc' -Passed $true -Detail ("{0} (supported {1}.0 - {2}.x)" -f $gccVersion, $minGccMajor, $maxGccMajor)
            }
        }
    }

    $msys2Tools = @(
        'usr/bin/bash.exe',
        'usr/bin/make.exe',
        'ucrt64/bin/gcc.exe',
        'ucrt64/bin/g++.exe',
        'ucrt64/bin/ar.exe',
        'ucrt64/bin/cmake.exe',
        'ucrt64/bin/ninja.exe',
        'ucrt64/bin/pkgconf.exe',
        'ucrt64/bin/python.exe',
        'ucrt64/bin/windres.exe',
        'ucrt64/bin/objdump.exe'
    )
    $missingTools = @(Get-MissingRelativePaths -Base $msys2Root -RelativePaths $msys2Tools)
    if ($missingTools.Count -gt 0) {
        $missingToolList = $missingTools -join ', '
        Write-Check -Name 'msys2 tools' -Passed $false -Detail ("missing: {0}" -f $missingToolList)
        $prereqProblems.Add("MSYS2 tools missing: $missingToolList")
    } else {
        Write-Check -Name 'msys2 tools' -Passed $true -Detail ("{0} tools found" -f $msys2Tools.Count)
    }

    $msys2Libraries = @(
        'ucrt64/include/GLFW/glfw3.h',
        'ucrt64/lib/libglfw3.dll.a',
        'ucrt64/include/EGL/egl.h',
        'ucrt64/include/GLES3/gl3.h',
        'ucrt64/lib/libEGL.dll.a',
        'ucrt64/lib/libGLESv2.dll.a',
        'ucrt64/include/openssl/ssl.h',
        'ucrt64/lib/libssl.dll.a',
        'ucrt64/lib/libcrypto.dll.a',
        'ucrt64/include/zlib.h',
        'ucrt64/lib/libz.dll.a',
        'ucrt64/include/regex.h',
        'ucrt64/lib/libsystre.dll.a',
        'ucrt64/include/tre/tre.h',
        'ucrt64/lib/libtre.dll.a',
        'ucrt64/include/boost/version.hpp',
        'ucrt64/include/vulkan/vulkan.h'
    )
    $missingLibraries = @(Get-MissingRelativePaths -Base $msys2Root -RelativePaths $msys2Libraries)
    if ($missingLibraries.Count -gt 0) {
        $missingLibraryList = $missingLibraries -join ', '
        Write-Check -Name 'msys2 libs' -Passed $false -Detail ("missing: {0}" -f $missingLibraryList)
        $prereqProblems.Add("MSYS2 libraries/headers missing: $missingLibraryList")
    } else {
        Write-Check -Name 'msys2 libs' -Passed $true -Detail ("{0} headers/libs found" -f $msys2Libraries.Count)
    }

    $toolchainRuntimeFiles = @(
        'ucrt64/etc/ssl/cert.pem',
        'ucrt64/bin/libwinpthread-1.dll',
        'ucrt64/bin/libgcc_s_seh-1.dll',
        'ucrt64/bin/libstdc++-6.dll',
        'ucrt64/bin/libsystre-0.dll',
        'ucrt64/bin/libtre-5.dll',
        'ucrt64/bin/libintl-8.dll',
        'ucrt64/bin/libiconv-2.dll'
    )
    $missingToolchainRuntime = @(Get-MissingRelativePaths -Base $msys2Root -RelativePaths $toolchainRuntimeFiles)
    if ($missingToolchainRuntime.Count -gt 0) {
        $missingToolchainRuntimeList = $missingToolchainRuntime -join ', '
        Write-Check -Name 'ucrt64 runtime' -Passed $false -Detail ("missing: {0}" -f $missingToolchainRuntimeList)
        $prereqProblems.Add("UCRT64 runtime files missing: $missingToolchainRuntimeList")
    } else {
        Write-Check -Name 'ucrt64 runtime' -Passed $true -Detail ("{0} files found" -f $toolchainRuntimeFiles.Count)
    }

    $submoduleChecks = @(
        @{ Name = 'astc-encoder'; Path = 'src/dependencies/astc-encoder/Source'; Directory = $true },
        @{ Name = 'sdl3'; Path = 'src/dependencies/sdl3/CMakeLists.txt'; Directory = $false }
    )
    $missingSubmodules = @()
    foreach ($submodule in $submoduleChecks) {
        $present = if ($submodule.Directory) {
            Test-Path -LiteralPath $submodule.Path -PathType Container
        } else {
            Test-Path -LiteralPath $submodule.Path -PathType Leaf
        }
        if (-not $present) { $missingSubmodules += $submodule.Name }
    }
    if ($missingSubmodules.Count -gt 0) {
        $missingSubmoduleList = $missingSubmodules -join ', '
        Write-Check -Name 'submodules' -Passed $false -Detail ("missing: {0} (run git submodule update --init --recursive)" -f $missingSubmoduleList)
        $prereqProblems.Add("Submodules not initialized: $missingSubmoduleList")
    } else {
        Write-Check -Name 'submodules' -Passed $true -Detail 'astc-encoder, sdl3 initialized'
    }

    $projectFiles = @(
        'src/version.json',
        'src/Makefile',
        'src/src/luna_epic_return.c',
        'src/toolchain-include/elf.h',
        'src/LICENSE',
        'src/LICENSE.simplewebp',
        'src/dependencies/astc-encoder/LICENSE.txt',
        'src/dependencies/sdl3/LICENSE.txt',
        'assets/app-icon.ico',
        'assets/desktop-logo.png',
        'assets/loading-car.png',
        'assets/loading-track.png',
        'mods/stats.lua'
    )
    $missingProjectFiles = @(Get-MissingRelativePaths -Base $PSScriptRoot -RelativePaths $projectFiles)
    if ($missingProjectFiles.Count -gt 0) {
        $missingProjectList = $missingProjectFiles -join ', '
        Write-Check -Name 'project files' -Passed $false -Detail ("missing: {0}" -f $missingProjectList)
        $prereqProblems.Add("Project files missing: $missingProjectList")
    } else {
        Write-Check -Name 'project files' -Passed $true -Detail ("{0} files found" -f $projectFiles.Count)
    }

    $runtimePathOk = Test-Path -LiteralPath $Runtime -PathType Container
    $runtimeRoot = if ($runtimePathOk) { (Resolve-Path -LiteralPath $Runtime).Path } else { $Runtime }
    $runtimeFiles = @(
        'runtime/openh264.dll',
        'glfw3.dll',
        'libcrypto-4-x64.dll',
        'libEGL.dll',
        'libGLESv2.dll',
        'libssl-4-x64.dll',
        'libz-1.dll',
        'zlib1.dll',
        'syslib-arm64/libc-pure.so',
        'syslib-arm64/liblunaria_guest.so',
        'syslib-arm64/libm.so',
        'syslib-arm64/libz.so'
    )
    $runtimeDirectories = @(
        'runtime/framework-res',
        'licenses'
    )
    if (-not $runtimePathOk) {
        Write-Check -Name 'lunaria runtime' -Passed $false -Detail ("directory not found: {0}" -f $Runtime)
        $prereqProblems.Add("Lunaria runtime: directory not found at $Runtime")
    } else {
        $missingRuntimeFiles = @(Get-MissingRelativePaths -Base $runtimeRoot -RelativePaths $runtimeFiles)
        $missingRuntimeDirectories = @(Get-MissingRelativePaths -Base $runtimeRoot -RelativePaths $runtimeDirectories -Directory)
        $missingRuntime = @($missingRuntimeFiles) + @($missingRuntimeDirectories)
        if ($missingRuntime.Count -gt 0) {
            $missingRuntimeList = $missingRuntime -join ', '
            Write-Check -Name 'lunaria runtime' -Passed $false -Detail ("missing: {0}" -f $missingRuntimeList)
            $prereqProblems.Add("Lunaria runtime missing entries: $missingRuntimeList")
        } else {
            Write-Check -Name 'lunaria runtime' -Passed $true -Detail ("{0} entries found at {1}" -f ($runtimeFiles.Count + $runtimeDirectories.Count), $runtimeRoot)
        }
    }

    if ($prereqProblems.Count -gt 0) {
        Write-Host ''
        foreach ($problem in $prereqProblems) {
            Write-Host ("  - {0}" -f $problem) -ForegroundColor Red
        }
        throw ("Prerequisites are not satisfied ({0} problem(s))." -f $prereqProblems.Count)
    }
    $prereqTimer.Stop()
    Write-Host ("  Prerequisites passed in {0}" -f (Format-Elapsed $prereqTimer.Elapsed)) -ForegroundColor Green

    [void](New-Item -ItemType Directory -Path '.cache' -Force)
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
    Write-StatusLine -Label 'Version' -Value $launcherVersion -ValueColor White
    $forcedRebuilds = @()
    if ($BuildAstcEncoder) { $forcedRebuilds += 'astc-encoder' }
    if ($BuildSdl3) { $forcedRebuilds += 'sdl3' }
    if ($BuildLunaria) { $forcedRebuilds += 'lunaria' }
    if ($forcedRebuilds.Count -gt 0) {
        Write-StatusLine -Label 'Forced rebuilds' -Value ($forcedRebuilds -join ', ') -ValueColor Magenta
    }

    $buildArgs = @()
    if ($BuildLunaria) { $buildArgs += '--build-lunaria' }
    if ($BuildSdl3) { $buildArgs += '--build-sdl3' }
    if ($BuildAstcEncoder) { $buildArgs += '--build-astc-encoder' }

    Write-Section -Step 2 -Total 5 -Title 'Dependencies'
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

    Write-Section -Step 3 -Total 5 -Title 'Packaging payload'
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

    Write-Section -Step 4 -Total 5 -Title 'Compiling launcher'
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

    Write-Section -Step 5 -Total 5 -Title 'Preparing mods'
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
        ('prerequisites ' + (Format-Elapsed $prereqTimer.Elapsed)),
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
