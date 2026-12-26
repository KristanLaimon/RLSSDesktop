[CmdletBinding(PositionalBinding = $false)]
param(
    [string]$Ndk = '',
    [string]$ReleaseTag = '',
    [string]$ReleaseBranch = '',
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

function Find-NdkToolchain {
    param([string]$Root)
    if (-not (Test-Path -LiteralPath $Root -PathType Container)) { return $null }
    $bases = New-Object System.Collections.Generic.List[string]
    if (Test-Path -LiteralPath (Join-Path $Root 'toolchains/llvm/prebuilt') -PathType Container) {
        $bases.Add($Root)
    }
    $children = @(Get-ChildItem -LiteralPath $Root -Directory -ErrorAction SilentlyContinue | Sort-Object Name -Descending)
    foreach ($child in $children) {
        if (Test-Path -LiteralPath (Join-Path $child.FullName 'toolchains/llvm/prebuilt') -PathType Container) {
            $bases.Add($child.FullName)
        }
    }
    foreach ($base in $bases) {
        $prebuiltRoot = Join-Path $base 'toolchains/llvm/prebuilt'
        foreach ($prebuilt in @(Get-ChildItem -LiteralPath $prebuiltRoot -Directory -ErrorAction SilentlyContinue)) {
            $binDir = Join-Path $prebuilt.FullName 'bin'
            if (Test-Path -LiteralPath (Join-Path $binDir 'clang.exe') -PathType Leaf) {
                return [pscustomobject]@{
                    Root    = $base
                    BinDir  = $binDir
                    Sysroot = (Join-Path $prebuilt.FullName 'sysroot')
                }
            }
        }
    }
    return $null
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
    $srcRuntimeDir = Join-Path $PSScriptRoot 'src/runtime'
    $srcSyslibDir = Join-Path $PSScriptRoot 'src/syslib-arm64'

    $ndkExplicit = if ($Ndk) { $Ndk } elseif ($env:LUNARIA_ANDROID_NDK) { $env:LUNARIA_ANDROID_NDK } else { 'requirements/android-ndk' }
    $ndkRoot = if ([IO.Path]::IsPathRooted($ndkExplicit)) { $ndkExplicit } else { Join-Path $PSScriptRoot $ndkExplicit }
    $ndkRoot = [IO.Path]::GetFullPath($ndkRoot)
    $ndkInfo = $null
    if (Test-Path -LiteralPath $ndkRoot -PathType Container) {
        $ndkZips = @(Get-ChildItem -LiteralPath $ndkRoot -Filter '*.zip' -File -ErrorAction SilentlyContinue | Sort-Object Name)
        $extractFailed = $false
        $tarExe = Join-Path $env:SystemRoot 'System32/tar.exe'
        foreach ($zip in $ndkZips) {
            Write-Host ("  Extracting {0} ..." -f $zip.Name) -ForegroundColor DarkGray
            if (Test-Path -LiteralPath $tarExe -PathType Leaf) {
                & $tarExe -xf $zip.FullName -C $ndkRoot
                $extractExit = $LASTEXITCODE
            } else {
                Expand-Archive -LiteralPath $zip.FullName -DestinationPath $ndkRoot -Force
                $extractExit = 0
            }
            if ($extractExit -ne 0) {
                $extractFailed = $true
                Write-Check -Name 'android ndk zip' -Passed $false -Detail ("failed to extract {0}" -f $zip.Name)
                $prereqProblems.Add("Android NDK: could not extract $($zip.FullName)")
            }
        }
        $ndkInfo = Find-NdkToolchain -Root $ndkRoot
        if ($null -ne $ndkInfo -and -not $extractFailed) {
            foreach ($zip in $ndkZips) {
                if (Test-Path -LiteralPath $zip.FullName) { Remove-Item -LiteralPath $zip.FullName -Force }
            }
        }
    }
    if ($null -eq $ndkInfo) {
        Write-Check -Name 'android ndk' -Passed $false -Detail ("not found under {0}" -f $ndkRoot)
        $prereqProblems.Add("Android NDK: place android-ndk-r30-windows.zip (or an extracted NDK) in '$ndkRoot' or pass -Ndk <path> - https://developer.android.com/ndk/downloads")
    } else {
        Write-Check -Name 'android ndk' -Passed $true -Detail $ndkInfo.BinDir
        $ndkLibz = Join-Path $ndkInfo.Sysroot 'usr/lib/aarch64-linux-android/libz.a'
        if (Test-Path -LiteralPath $ndkLibz -PathType Leaf) {
            Write-Check -Name 'ndk sysroot' -Passed $true -Detail 'libz.a found'
        } else {
            Write-Check -Name 'ndk sysroot' -Passed $false -Detail ("missing {0}" -f $ndkLibz)
            $prereqProblems.Add("Android NDK: sysroot is missing usr/lib/aarch64-linux-android/libz.a under $($ndkInfo.Sysroot)")
        }
        $ndkLld = Join-Path $ndkInfo.BinDir 'ld.lld.exe'
        if (-not (Test-Path -LiteralPath $ndkLld -PathType Leaf)) {
            Write-Check -Name 'ndk linker' -Passed $false -Detail ("missing {0}" -f $ndkLld)
            $prereqProblems.Add("Android NDK: ld.lld.exe not found in $($ndkInfo.BinDir)")
        }
    }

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

    if ($msys2Ready) {
        $fetchToolChecks = @(
            @{ Name = 'curl'; Paths = @('usr/bin/curl.exe', 'ucrt64/bin/curl.exe'); Package = 'curl' },
            @{ Name = 'unzip'; Paths = @('usr/bin/unzip.exe'); Package = 'unzip' },
            @{ Name = 'bunzip2'; Paths = @('usr/bin/bunzip2.exe'); Package = 'bzip2' },
            @{ Name = 'python3'; Paths = @('ucrt64/bin/python3.exe', 'usr/bin/python3.exe'); Package = 'mingw-w64-ucrt-x86_64-python' }
        )
        function Get-MissingFetchTools {
            $missing = @()
            foreach ($check in $fetchToolChecks) {
                $found = $false
                foreach ($rel in $check.Paths) {
                    if (Test-Path -LiteralPath (Join-Path $msys2Root $rel) -PathType Leaf) { $found = $true; break }
                }
                if (-not $found) { $missing += $check }
            }
            return $missing
        }
        $missingFetchTools = @(Get-MissingFetchTools)
        if ($missingFetchTools.Count -gt 0) {
            $packageNames = @($missingFetchTools | ForEach-Object { $_.Package } | Select-Object -Unique)
            $pacman = Join-Path $msys2Root 'usr/bin/pacman.exe'
            if (Test-Path -LiteralPath $pacman -PathType Leaf) {
                Write-Host ("  Installing missing MSYS2 fetch tools: {0}" -f ($packageNames -join ', ')) -ForegroundColor Yellow
                $previousMsystem = $env:MSYSTEM
                $env:MSYSTEM = 'UCRT64'
                try {
                    $pacmanOutput = & $pacman -S --needed --noconfirm @packageNames 2>&1
                    $pacmanExit = $LASTEXITCODE
                } finally {
                    if ($null -eq $previousMsystem) { Remove-Item Env:\MSYSTEM -ErrorAction SilentlyContinue } else { $env:MSYSTEM = $previousMsystem }
                }
                if ($pacmanExit -ne 0) {
                    Write-Host ("  pacman failed ({0})" -f $pacmanExit) -ForegroundColor Red
                    $pacmanOutput | Select-Object -Last 5 | ForEach-Object { Write-Host ("  " + [string]$_) -ForegroundColor DarkGray }
                }
                $missingFetchTools = @(Get-MissingFetchTools)
            }
        }
        if ($missingFetchTools.Count -eq 0) {
            Write-Check -Name 'msys2 fetch tools' -Passed $true -Detail 'curl, unzip, bunzip2, python3'
        } else {
            $missingNames = @($missingFetchTools | ForEach-Object { $_.Name }) -join ', '
            $manualPackages = @($missingFetchTools | ForEach-Object { $_.Package } | Select-Object -Unique) -join ' '
            Write-Check -Name 'msys2 fetch tools' -Passed $false -Detail ("missing: {0}" -f $missingNames)
            $prereqProblems.Add("MSYS2 fetch tools missing: $missingNames (run in MSYS2: pacman -S --needed $manualPackages)")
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
        'src/LICENSE.unicode',
        'src/src/lib/musl/COPYRIGHT',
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
    $launcherUpdateVersion = $metadata.version
    if ($ReleaseTag) {
        if ($ReleaseTag -cnotmatch '\Av(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)(?:-[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?\z') {
            throw "Invalid release tag '$ReleaseTag'. Use vMAJOR.MINOR.PATCH with an optional prerelease suffix."
        }
        $launcherUpdateVersion = $ReleaseTag
    }
    $branchName = & git branch --show-current
    if ($LASTEXITCODE -ne 0) { throw 'No se pudo obtener la rama de Git.' }
    if (-not $branchName -and $ReleaseTag) {
        $tagMessage = & git for-each-ref --format='%(contents)' "refs/tags/$ReleaseTag"
        if ($LASTEXITCODE -ne 0) { throw "Could not read the annotation for '$ReleaseTag'." }
        $tagBranch = [regex]::Match(($tagMessage -join "`n"), '(?m)^Release-Branch: (?<name>\S+)$')
        $branchName = if ($tagBranch.Success) { $tagBranch.Groups['name'].Value } else { $ReleaseBranch }
    }
    if (-not $branchName) { $branchName = 'detached' }
    $commitID = & git rev-parse --short HEAD
    if ($LASTEXITCODE -ne 0 -or -not $commitID) { throw 'No se pudo obtener el commit de Git.' }
    $launcherVersion = "$launcherUpdateVersion-$branchName-$commitID"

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
        },
        [pscustomobject]@{
            Name = 'runtime-assets'
            Force = $false
            Artifacts = @(
                (Join-Path $srcRuntimeDir 'openh264.dll'),
                (Join-Path $srcRuntimeDir 'framework-res/resources.arsc'),
                (Join-Path $srcSyslibDir 'libm.so'),
                (Join-Path $srcSyslibDir 'libc-pure.so'),
                (Join-Path $srcSyslibDir 'libz.so'),
                (Join-Path $srcSyslibDir 'liblunaria_guest.so')
            )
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
    $previousNdk = $env:LUNARIA_ANDROID_NDK
    $env:SWIPE_EVENTS = '1'
    if ($null -ne $ndkInfo) {
        $env:LUNARIA_ANDROID_NDK = $ndkInfo.Root
    }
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
        if ($null -eq $previousNdk) {
            Remove-Item Env:\LUNARIA_ANDROID_NDK -ErrorAction SilentlyContinue
        } else {
            $env:LUNARIA_ANDROID_NDK = $previousNdk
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
    foreach ($asset in @(
            (Join-Path $srcRuntimeDir 'openh264.dll'),
            (Join-Path $srcRuntimeDir 'framework-res/resources.arsc'),
            (Join-Path $srcSyslibDir 'libm.so'),
            (Join-Path $srcSyslibDir 'libc-pure.so'),
            (Join-Path $srcSyslibDir 'libz.so'),
            (Join-Path $srcSyslibDir 'liblunaria_guest.so'))) {
        if (-not (Test-Path -LiteralPath $asset -PathType Leaf)) {
            throw "Falta runtime asset: $asset"
        }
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
        'runtime/openh264.dll' = (Join-Path $srcRuntimeDir 'openh264.dll')
        'licenses/musl.txt' = 'src/src/lib/musl/COPYRIGHT'
        'licenses/unicode.txt' = 'src/LICENSE.unicode'
        'runtime/desktop-logo.png' = 'assets/desktop-logo.png'
        'runtime/loading-car.png' = 'assets/loading-car.png'
        'runtime/loading-track.png' = 'assets/loading-track.png'
    }
    $runtimeDLLs = @(
        'glfw3.dll', 'libcrypto-4-x64.dll', 'libEGL.dll', 'libGLESv2.dll',
        'libssl-4-x64.dll', 'libz-1.dll', 'zlib1.dll'
    )
    foreach ($dll in $runtimeDLLs) {
        $portableFiles[$dll] = Join-Path $toolchainBin $dll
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
        $portableFiles[$relative] = Join-Path $srcSyslibDir $name
    }
    $frameworkDir = Join-Path $srcRuntimeDir 'framework-res'
    foreach ($file in Get-ChildItem -LiteralPath $frameworkDir -File -Recurse) {
        if ($file.Extension -in @('.apk', '.apks', '.apkm', '.xapk', '.aab', '.obb')) {
            throw "El runtime contiene un archivo de aplicación Android: $($file.FullName)"
        }
        $relative = 'runtime/framework-res/' + $file.FullName.Substring($frameworkDir.Length + 1).Replace('\', '/')
        $portableFiles[$relative] = $file.FullName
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

    $devRuntime = Join-Path $PSScriptRoot '.cache/dev-runtime'
    [void](New-Item -ItemType Directory -Path $devRuntime -Force)
    $stagedCount = 0
    foreach ($relative in $portableFiles.Keys) {
        $source = (Resolve-Path -LiteralPath $portableFiles[$relative]).Path
        $destination = Join-Path $devRuntime $relative
        $destinationDir = Split-Path -Parent $destination
        if (-not (Test-Path -LiteralPath $destinationDir -PathType Container)) {
            [void](New-Item -ItemType Directory -Path $destinationDir -Force)
        }
        $sourceInfo = Get-Item -LiteralPath $source
        $needsCopy = $true
        if (Test-Path -LiteralPath $destination -PathType Leaf) {
            $destinationInfo = Get-Item -LiteralPath $destination
            if ($destinationInfo.Length -eq $sourceInfo.Length -and
                $destinationInfo.LastWriteTimeUtc -eq $sourceInfo.LastWriteTimeUtc) {
                $needsCopy = $false
            }
        }
        if ($needsCopy) {
            Copy-Item -LiteralPath $source -Destination $destination -Force
            $stagedCount++
        }
    }
    Write-Host ("  Dev runtime staged at .cache/dev-runtime ({0} files updated)" -f $stagedCount) -ForegroundColor DarkGray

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
        & go build -trimpath -ldflags "-H=windowsgui -X=main.launcherVersion=$launcherVersion -X=main.launcherUpdateVersion=$launcherUpdateVersion" -o dist/RLSSDesk.exe ./cmd/sideswipe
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
