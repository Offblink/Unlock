$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$project = Join-Path $root 'src\ForcedFileOps\ForcedFileOps.csproj'
$built = Join-Path $root 'src\ForcedFileOps\bin\Release\net48\ForcedFileOps.exe'

if (-not (Test-Path $built)) {
    Write-Host 'Building ForcedFileOps...'
    & dotnet build $project -c Release --nologo -v q
    if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
}

$targetDir = Join-Path $env:LOCALAPPDATA 'Programs\ForcedFileOps'
New-Item -ItemType Directory -Force -Path $targetDir | Out-Null

$targetExe = Join-Path $targetDir 'ForcedFileOps.exe'
Copy-Item -Path $built -Destination $targetExe -Force

# WinExe 用 & 调用不会等待，必须 Start-Process -Wait 才能拿到退出码
$p = Start-Process -FilePath $targetExe -ArgumentList '--install' -Wait -PassThru
if ($p.ExitCode -ne 0) { throw ('Menu registration failed: ' + $p.ExitCode) }

Write-Host ''
Write-Host ('Installed: ' + $targetExe)
Write-Host 'Right-click any file or folder, then choose "Force Actions" (on Windows 11 under "Show more options").'
exit 0
