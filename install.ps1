$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$project = Join-Path $root 'src\Unlock\Unlock.csproj'
$built = Join-Path $root 'src\Unlock\bin\Release\net48\Unlock.exe'

if (-not (Test-Path $built)) {
    $sibling = Join-Path $root 'Unlock.exe'
    if (Test-Path $sibling) { $built = $sibling }
}

if (-not (Test-Path $built)) {
    Write-Host 'Building Unlock...'
    & dotnet build $project -c Release --nologo -v q
    if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
}

$targetDir = Join-Path $env:LOCALAPPDATA 'Programs\Unlock'
New-Item -ItemType Directory -Force -Path $targetDir | Out-Null

$targetExe = Join-Path $targetDir 'Unlock.exe'
Copy-Item -Path $built -Destination $targetExe -Force

# WinExe 用 & 调用不会等待，必须 Start-Process -Wait 才能拿到退出码
$p = Start-Process -FilePath $targetExe -ArgumentList '--install' -Wait -PassThru
if ($p.ExitCode -ne 0) { throw ('Menu registration failed: ' + $p.ExitCode) }

Write-Host ''
Write-Host ('Installed: ' + $targetExe)
Write-Host 'Right-click any file or folder, then choose "Unlock" (on Windows 11 under "Show more options").'
exit 0
