# Builds everything a release holds: the installer, its icon, and the index.json that lets UniGetUI
# install and update from it. Needs Inno Setup 6.
# Format: https://github.com/Devolutions/UniGetUI/blob/main/docs/WINDOWS_INSTALLER_FEEDS.md
param(
    [string]$Version = (Get-Content (Join-Path $PSScriptRoot '..\VERSION')).Trim(),
    [string]$Out = (Join-Path $PSScriptRoot '..\dist\release')
)
$ErrorActionPreference = 'Stop'
$iscc = "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe" | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'Install Inno Setup 6 first: winget install JRSoftware.InnoSetup' }

$bin = Join-Path $Out 'bin'
& "$PSScriptRoot\..\build.ps1" -Out $bin -Version $Version
$bin = (Resolve-Path $bin).Path
& $iscc /Qp "/DBin=$bin" "$PSScriptRoot\IdleTray.iss"
if ($LASTEXITCODE) { throw 'Building the installer failed' }

Move-Item "$bin\IdleTray-$Version-setup.exe" $Out -Force
Copy-Item "$PSScriptRoot\..\IdleTray.ico" $Out
$file = Get-Item (Join-Path $Out "IdleTray-$Version-setup.exe")
$index = [ordered]@{
    version         = 1
    packages        = @()
    windowsPackages = @(
        [ordered]@{
            id            = 'Comprehensive-Jason.IdleTray'
            name          = 'Idle Tray'
            version       = $Version
            file          = $file.Name
            sha256        = (Get-FileHash $file -Algorithm SHA256).Hash.ToLowerInvariant()
            size          = $file.Length
            architectures = @('x64')
            icon          = 'IdleTray.ico'
            windows       = [ordered]@{
                installer          = 'inno'
                uninstallKey       = 'IdleTray_is1'
                installArguments   = '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP-'
                uninstallArguments = '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART'
                scope              = 'user'
            }
        }
    )
} | ConvertTo-Json -Depth 5
[IO.File]::WriteAllText((Join-Path $file.DirectoryName 'index.json'), $index)
