[CmdletBinding(PositionalBinding = $false)]
param(
    [Alias('no-astc')]
    [switch]$NoAstc,
    [Parameter(ValueFromRemainingArguments = $true)]
    [string[]]$ExtraArgs
)

$ErrorActionPreference = 'Stop'

foreach ($arg in $ExtraArgs) {
    switch ($arg) {
        '--no-astc' { $NoAstc = $true }
        default { throw "Unknown argument: $arg" }
    }
}

function Format-Elapsed {
    param([TimeSpan]$Elapsed)
    if ($Elapsed.TotalHours -ge 1) {
        return $Elapsed.ToString('hh\:mm\:ss\.ff')
    }
    return $Elapsed.ToString('mm\:ss\.ff')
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

$totalTimer = [Diagnostics.Stopwatch]::StartNew()

Push-Location -LiteralPath $PSScriptRoot
try {
    $msys2Root = if ($env:MSYS2_ROOT) { $env:MSYS2_ROOT } else { 'C:\msys64' }
    $toolchainBin = Join-Path $msys2Root 'ucrt64/bin'
    $bashPath = Join-Path $msys2Root 'usr/bin/bash.exe'

    $phases = New-Object System.Collections.Generic.List[object]
    $phases.Add([pscustomobject]@{ Name = 'go'; Title = 'Go unit tests (cmd/sideswipe)' })
    $phases.Add([pscustomobject]@{ Name = 'launcher'; Title = 'Launcher test (tests/test-launcher.ps1)' })
    $phases.Add([pscustomobject]@{ Name = 'training'; Title = 'Offline map launcher test (tests/test-training.ps1)' })
    $phases.Add([pscustomobject]@{ Name = 'build'; Title = 'Incremental build test (tests/test-build-dependencies.sh)' })
    $phases.Add([pscustomobject]@{ Name = 'runtime'; Title = 'Runtime test (tests/test-runtime.ps1)' })
    if (-not $NoAstc) {
        $phases.Add([pscustomobject]@{ Name = 'astc'; Title = 'ASTC test (scripts/test-astc.sh)' })
    }
    $total = $phases.Count + 1

    Write-Host ''
    Write-Host '  RLSSDesk tests' -ForegroundColor White
    Write-Section -Step 1 -Total $total -Title 'Prerequisites'
    $prereqProblems = New-Object System.Collections.Generic.List[string]

    $msys2Ready = Test-Path -LiteralPath $bashPath -PathType Leaf
    if ($msys2Ready) {
        $msys2Root = (Resolve-Path -LiteralPath $msys2Root).Path
        $bashPath = Join-Path $msys2Root 'usr/bin/bash.exe'
        $toolchainBin = Join-Path $msys2Root 'ucrt64/bin'
        Write-Check -Name 'msys2' -Passed $true -Detail $msys2Root
    } else {
        Write-Check -Name 'msys2' -Passed $false -Detail ("not found at {0} (set MSYS2_ROOT)" -f $msys2Root)
        $prereqProblems.Add("MSYS2: usr/bin/bash.exe not found under '$msys2Root'")
    }

    $requiredTools = @('ucrt64/bin/gcc.exe', 'ucrt64/bin/g++.exe')
    foreach ($relative in $requiredTools) {
        $full = Join-Path $msys2Root $relative
        if (Test-Path -LiteralPath $full -PathType Leaf) {
            Write-Check -Name ('msys2 ' + (Split-Path -Leaf $relative)) -Passed $true -Detail $full
        } else {
            Write-Check -Name ('msys2 ' + (Split-Path -Leaf $relative)) -Passed $false -Detail ("missing {0}" -f $full)
            $prereqProblems.Add("MSYS2 tool missing: $full")
        }
    }

    if (-not $NoAstc) {
        $astcTools = @('ucrt64/bin/cmake.exe', 'ucrt64/bin/ninja.exe')
        foreach ($relative in $astcTools) {
            $full = Join-Path $msys2Root $relative
            if (Test-Path -LiteralPath $full -PathType Leaf) {
                Write-Check -Name ('msys2 ' + (Split-Path -Leaf $relative)) -Passed $true -Detail $full
            } else {
                Write-Check -Name ('msys2 ' + (Split-Path -Leaf $relative)) -Passed $false -Detail ("missing {0}" -f $full)
                $prereqProblems.Add("MSYS2 tool missing: $full")
            }
        }
    }

    $sdlPrefix = Join-Path $PSScriptRoot '.cache/sdl3/prefix'
    if (Test-Path -LiteralPath (Join-Path $sdlPrefix 'bin/SDL3.dll') -PathType Leaf) {
        Write-Check -Name 'sdl3 cache' -Passed $true -Detail $sdlPrefix
    } else {
        Write-Check -Name 'sdl3 cache' -Passed $false -Detail ("not built yet ({0}); run ./build.ps1 --build-sdl3" -f $sdlPrefix)
        $prereqProblems.Add("SDL3 build missing under $sdlPrefix (run ./build.ps1 --build-sdl3)")
    }

    $goCommand = Get-Command go -ErrorAction SilentlyContinue
    if (-not $goCommand) {
        Write-Check -Name 'go' -Passed $false -Detail 'not found on PATH'
        $prereqProblems.Add('Go: not found on PATH')
    } else {
        Write-Check -Name 'go' -Passed $true -Detail ([string](& $goCommand.Source version))
    }

    if ($prereqProblems.Count -gt 0) {
        Write-Host ''
        foreach ($problem in $prereqProblems) {
            Write-Host ("  - {0}" -f $problem) -ForegroundColor Red
        }
        throw ("Prerequisites are not satisfied ({0} problem(s))." -f $prereqProblems.Count)
    }

    $previousPath = $env:PATH
    $previousMsystem = $env:MSYSTEM
    $previousGoCache = $env:GOCACHE
    $previousGoModCache = $env:GOMODCACHE
    $previousCgo = $env:CGO_ENABLED
    $previousCC = $env:CC
    $previousGoos = $env:GOOS
    $previousGoarch = $env:GOARCH
    $previousMsys2Root = $env:MSYS2_ROOT

    $results = New-Object System.Collections.Generic.List[object]
    $step = 1
    try {
        $env:MSYS2_ROOT = $msys2Root
        $env:PATH = "$toolchainBin;$env:PATH"

        foreach ($phase in $phases) {
            $step++
            Write-Section -Step $step -Total $total -Title $phase.Title
            $phaseTimer = [Diagnostics.Stopwatch]::StartNew()
            $output = @()
            $exitCode = 0
            $previousPhaseEap = $ErrorActionPreference
            $ErrorActionPreference = 'Continue'
            try {
                switch ($phase.Name) {
                    'go' {
                        $env:GOCACHE = Join-Path $PSScriptRoot '.cache/go-cache'
                        $env:GOMODCACHE = Join-Path $PSScriptRoot '.cache/go-mod'
                        $env:CGO_ENABLED = '1'
                        $env:GOOS = 'windows'
                        $env:GOARCH = 'amd64'
                        $env:CC = Join-Path $toolchainBin 'gcc.exe'
                        $output = @(& go test ./... 2>&1 | ForEach-Object { [string]$_ })
                        $exitCode = $LASTEXITCODE
                    }
                    'launcher' {
                        $output = @(& powershell.exe -NoProfile -File (Join-Path $PSScriptRoot 'tests/test-launcher.ps1') 2>&1 |
                            ForEach-Object { [string]$_ })
                        $exitCode = $LASTEXITCODE
                    }
                    'training' {
                        $output = @(& powershell.exe -NoProfile -File (Join-Path $PSScriptRoot 'tests/test-training.ps1') 2>&1 |
                            ForEach-Object { [string]$_ })
                        $exitCode = $LASTEXITCODE
                    }
                    'runtime' {
                        $output = @(& powershell.exe -NoProfile -File (Join-Path $PSScriptRoot 'tests/test-runtime.ps1') 2>&1 |
                            ForEach-Object { [string]$_ })
                        $exitCode = $LASTEXITCODE
                    }
                    'build' {
                        $env:MSYSTEM = 'UCRT64'
                        $output = @(& $bashPath ./tests/test-build-dependencies.sh 2>&1 | ForEach-Object { [string]$_ })
                        $exitCode = $LASTEXITCODE
                    }
                    'astc' {
                        $env:MSYSTEM = 'UCRT64'
                        $output = @(& $bashPath ./scripts/test-astc.sh 2>&1 | ForEach-Object { [string]$_ })
                        $exitCode = $LASTEXITCODE
                    }
                }
            } catch {
                $output += [string]$_
                $exitCode = 1
            } finally {
                $ErrorActionPreference = $previousPhaseEap
            }
            $phaseTimer.Stop()

            $passed = ($exitCode -eq 0)
            if ($passed) {
                Write-Host ("  PASS  {0}" -f (Format-Elapsed $phaseTimer.Elapsed)) -ForegroundColor Green
                if ($output.Count -gt 0) {
                    $output | Select-Object -Last 3 | ForEach-Object { Write-Host ("    " + $_) -ForegroundColor DarkGray }
                }
            } else {
                Write-Host ("  FAIL  exit code {0} after {1}" -f $exitCode, (Format-Elapsed $phaseTimer.Elapsed)) -ForegroundColor Red
                foreach ($line in $output) {
                    if ($line -match '(?i)\bfail\b|\berror\b') {
                        Write-Host ("    " + $line) -ForegroundColor Red
                    } else {
                        Write-Host ("    " + $line) -ForegroundColor DarkGray
                    }
                }
            }
            $results.Add([pscustomobject]@{
                    Name    = $phase.Name
                    Passed  = $passed
                    Exit    = $exitCode
                    Elapsed = $phaseTimer.Elapsed
                })
        }
    } finally {
        $env:PATH = $previousPath
        $env:MSYSTEM = $previousMsystem
        $env:GOCACHE = $previousGoCache
        $env:GOMODCACHE = $previousGoModCache
        $env:CGO_ENABLED = $previousCgo
        $env:CC = $previousCC
        $env:GOOS = $previousGoos
        $env:GOARCH = $previousGoarch
        $env:MSYS2_ROOT = $previousMsys2Root
    }

    $totalTimer.Stop()
    $failed = @($results | Where-Object { -not $_.Passed })
    Write-Host ''
    Write-Host ('  ' + ('=' * 56)) -ForegroundColor DarkCyan
    foreach ($result in $results) {
        Write-Host ("  {0,-10}" -f $result.Name) -ForegroundColor White -NoNewline
        if ($result.Passed) {
            Write-Host ' PASS ' -ForegroundColor Green -NoNewline
        } else {
            Write-Host ' FAIL ' -ForegroundColor Red -NoNewline
        }
        Write-Host (" {0}" -f (Format-Elapsed $result.Elapsed)) -ForegroundColor DarkGray
    }
    Write-StatusLine -Label 'Total time' -Value (Format-Elapsed $totalTimer.Elapsed) -ValueColor White
    if ($failed.Count -gt 0) {
        Write-Host ''
        Write-Host ("  Test run failed ({0} of {1} phases)" -f $failed.Count, $results.Count) -ForegroundColor Red
        Write-Host ('  ' + ('=' * 56)) -ForegroundColor DarkCyan
        exit 1
    }
    Write-Host ''
    Write-Host ("  All {0} test phases passed" -f $results.Count) -ForegroundColor Green
    Write-Host ('  ' + ('=' * 56)) -ForegroundColor DarkCyan
} catch {
    if ($totalTimer.IsRunning) { $totalTimer.Stop() }
    Write-Host ''
    Write-Host ("  Test run failed after {0}" -f (Format-Elapsed $totalTimer.Elapsed)) -ForegroundColor Red
    throw
} finally {
    Pop-Location
}
