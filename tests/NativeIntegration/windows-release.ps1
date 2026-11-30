# $runId names this run's uploaded archive and private extraction directory.
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$archive = Join-Path $env:USERPROFILE "$runId.zip"
$work = Join-Path $env:TEMP $runId
$player = $null
try {
    Expand-Archive -LiteralPath $archive -DestinationPath $work
    $log = Join-Path $work 'player.log'
    $player = Start-Process -FilePath (Join-Path $work 'NativeSmoke.exe') -WorkingDirectory $work -PassThru `
        -ArgumentList ('-batchmode -nographics -logFile "' + $log + '"')
    if (!$player.WaitForExit(90000)) { throw 'Windows playback timed out.' }
    $lines = Get-Content -LiteralPath $log
    $lines
    if ($player.ExitCode -ne 0 -or !($lines -match 'NOTAMORPH_NATIVE_OK') -or
        ($lines -match 'FMOD initialized on nosound')) {
        throw 'Windows playback did not pass.'
    }
} finally {
    if ($player -and !$player.HasExited) { $player.Kill(); $player.WaitForExit() }
    if (Test-Path $work) { Remove-Item -LiteralPath $work -Recurse -Force }
    if (Test-Path $archive) { Remove-Item -LiteralPath $archive -Force }
}
