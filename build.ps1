param([switch]$Test)
$build = Join-Path $PSScriptRoot 'build.cmd'
if ($Test) { & $build test } else { & $build }
exit $LASTEXITCODE
