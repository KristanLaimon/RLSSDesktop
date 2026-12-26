$ErrorActionPreference = 'Stop'
$target = $env:RLSSDESK_UPDATE_TARGET
$staged = $env:RLSSDESK_UPDATE_STAGED
$backup = "$staged.bak"
$mutex = [Threading.Mutex]::new($false, $env:RLSSDESK_UPDATE_MUTEX)
$locked = $false
try {
    $parent = Get-Process -Id ([int]$env:RLSSDESK_UPDATE_PARENT) -ErrorAction SilentlyContinue
    if ($parent -and -not $parent.WaitForExit(45000)) {
        throw 'Timed out waiting for RLSSDesk to close.'
    }
    try {
        $locked = $mutex.WaitOne(45000)
    } catch [Threading.AbandonedMutexException] {
        $locked = $true
    }
    if (-not $locked) { throw 'Another RLSSDesk update is in progress.' }
    if ((Get-FileHash -LiteralPath $staged -Algorithm SHA256).Hash -ne $env:RLSSDESK_UPDATE_DIGEST) {
        throw 'The staged update failed checksum verification.'
    }
    if ((Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash -ne $env:RLSSDESK_UPDATE_ORIGINAL) {
        throw 'RLSSDesk changed while the update was downloading. Reopen it and check again.'
    }

    [IO.File]::Replace($staged, $target, $backup, $true)
    try {
        $start = [Diagnostics.ProcessStartInfo]::new($target)
        $start.UseShellExecute = $false
        $start.WorkingDirectory = [IO.Path]::GetDirectoryName($target)
        foreach ($entry in Get-ChildItem Env:RLSSDESK_UPDATE_*) {
            $start.EnvironmentVariables.Remove($entry.Name)
        }
        $process = [Diagnostics.Process]::Start($start)
        $process.Dispose()
    } catch {
        [IO.File]::Replace($backup, $target, [NullString]::Value, $true)
        throw
    }
    Remove-Item -LiteralPath $backup -Force -ErrorAction SilentlyContinue
} catch {
    if ([IO.File]::Exists($backup) -and -not [IO.File]::Exists($target)) {
        [IO.File]::Move($backup, $target)
    }
    Add-Type -AssemblyName System.Windows.Forms
    [void][Windows.Forms.MessageBox]::Show("$env:RLSSDESK_UPDATE_ERROR`n`n$($_.Exception.Message)", 'RLSSDesk')
    exit 1
} finally {
    Remove-Item -LiteralPath $staged -Force -ErrorAction SilentlyContinue
    if ($locked) { $mutex.ReleaseMutex() }
    $mutex.Dispose()
}
