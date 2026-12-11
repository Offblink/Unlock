$ErrorActionPreference = 'Stop'

$targetDir = Join-Path $env:LOCALAPPDATA 'Programs\ForcedFileOps'
$exe = Join-Path $targetDir 'ForcedFileOps.exe'

if (Test-Path $exe) {
    $p = Start-Process -FilePath $exe -ArgumentList '--uninstall' -Wait -PassThru
    if ($p.ExitCode -ne 0) { throw ('Menu unregistration failed: ' + $p.ExitCode) }
}

if (Test-Path $targetDir) {
    Remove-Item -Path $targetDir -Recurse -Force
}

Write-Host 'Uninstalled.'
exit 0
