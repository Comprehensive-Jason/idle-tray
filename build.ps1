# Builds with the C# compiler that ships with Windows; nothing to install.
param([string]$Out = (Join-Path $PSScriptRoot 'dist'))
$ErrorActionPreference = 'Stop'
$compiler = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
[void][IO.Directory]::CreateDirectory($out)
$shared = 'Module', 'Memory', 'Audio', 'NeverTouch', 'ScreenView', 'TrimModule', 'Icons', 'Panel' | ForEach-Object { "$PSScriptRoot\$_.cs" }
$shared += (Get-ChildItem "$PSScriptRoot\Apps" -Recurse -Filter *.cs).FullName
$flags = '/nologo', '/warnaserror', '/optimize+', '/platform:x64', "/win32manifest:$PSScriptRoot\app.manifest"
$flags += 'Management', 'Web.Extensions', 'Windows.Forms', 'Drawing' | ForEach-Object { "/r:System.$_.dll" }
$flags += "/win32icon:$PSScriptRoot\IdleTray.ico"
& $compiler @flags "/out:$out\Checks.exe" @shared "$PSScriptRoot\Checks.cs"
if ($LASTEXITCODE) { throw 'Compiling the checks failed' }
& "$out\Checks.exe"
if ($LASTEXITCODE) { throw 'Checks failed' }
& $compiler @flags /target:winexe "/out:$out\IdleTray.exe" @shared "$PSScriptRoot\Program.cs"
if ($LASTEXITCODE) { throw 'Build failed' }
