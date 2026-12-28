# Tests a release before it is published: installs an older build with the real UniGetUI, updates it
# while it runs, reinstalls it while it doesn't, and uninstalls it.
# Changes the computer it runs on, so only use it on a throwaway Windows machine. Needs a desktop, and
# setup-unigetui.ps1 run beforehand as administrator with -Feed http://localhost:8123/
param(
    [Parameter(Mandatory)][string]$Old,        # folder made by release.ps1 with an older -Version
    [Parameter(Mandatory)][string]$New,        # folder made by release.ps1
    [Parameter(Mandatory)][string]$UniGetUI,   # folder with UniGetUI.exe and uniget.exe
    [string]$Work = (Join-Path ([IO.Path]::GetTempPath()) 'idle-tray-test')
)
$ErrorActionPreference = 'Stop'
$id     = 'Comprehensive-Jason.IdleTray'
$exe    = "$env:LOCALAPPDATA\Programs\Idle Tray\IdleTray.exe"
$log    = "$env:LOCALAPPDATA\IdleTray\activity.log"
$link   = "$env:APPDATA\Microsoft\Windows\Start Menu\Programs\Idle Tray.lnk"
$run    = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$apps   = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\IdleTray_is1'
$feed   = (New-Item -ItemType Directory -Force "$Work\feed").FullName
$failed = [Collections.Generic.List[string]]::new()

function Step($text) { Write-Host "`n== $(Get-Date -Format HH:mm:ss) $text" }
function Check($what, $ok, $detail) {
    Write-Host "$(if ($ok) { 'ok    ' } else { 'FAILED' }) $what $(if ($detail) { "($detail)" })"
    if (-not $ok) { $failed.Add($what) }
}
function Version($folder) { ([IO.File]::ReadAllText((Resolve-Path "$folder\index.json").Path) | ConvertFrom-Json).windowsPackages[0].version }
function Publish($folder) {
    Copy-Item "$folder\*.exe", "$folder\*.ico" $feed -Force
    Copy-Item "$folder\index.json" $feed -Force
}
function Running { @(Get-Process IdleTray -ErrorAction SilentlyContinue) }
function SignIn { (Get-ItemProperty $run).IdleTray }
function InstalledVersion { if (Test-Path $exe) { (Get-Item $exe).VersionInfo.ProductVersion } }
function WaitUntil([scriptblock]$test) { for ($i = 0; $i -lt 40 -and -not (& $test); $i++) { Start-Sleep -Milliseconds 250 } }
function UniGet([string[]]$arguments) {
    # Windows PowerShell turns a program's error output into errors, which must not stop the test.
    $ErrorActionPreference = 'Continue'
    $text = & "$UniGetUI\uniget.exe" @arguments 2>&1 | Out-String
    Write-Host "> uniget $arguments (exit $LASTEXITCODE)`n$text"
    $text
}
function Offered($version) {
    (UniGet 'package', 'updates', '--manager', 'installer', '--refresh') -match "`"newVersion`": `"$([regex]::Escape($version))`""
}

$oldVersion = Version $Old
$newVersion = Version $New
if (Test-Path $apps) { throw 'Idle Tray is installed here already.' }

Step 'Start UniGetUI, with the feed served from this computer'
Publish $Old
$serve = @'
param($Folder)
$listener = [Net.HttpListener]::new()
$listener.Prefixes.Add('http://localhost:8123/')
$listener.Start()
while ($true) {
    $c = $listener.GetContext()
    $file = Join-Path $Folder $c.Request.Url.AbsolutePath
    if (Test-Path $file -PathType Leaf) {
        $bytes = [IO.File]::ReadAllBytes($file)
        $c.Response.ContentType = 'application/octet-stream'   # as GitHub does; without it, UniGetUI shows no icon
        $c.Response.ContentLength64 = $bytes.Length
        if ($c.Request.HttpMethod -ne 'HEAD') { $c.Response.OutputStream.Write($bytes, 0, $bytes.Length) }
    } else { $c.Response.StatusCode = 404 }
    $c.Response.Close()
}
'@
[IO.File]::WriteAllText("$Work\serve.ps1", $serve)
$server = Start-Process powershell -PassThru -WindowStyle Hidden -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File `"$Work\serve.ps1`" `"$feed`""
$uni = Start-Process "$UniGetUI\UniGetUI.exe" -ArgumentList '--headless' -PassThru -WindowStyle Hidden
try {
    for ($i = 0; $i -lt 90; $i++) {
        if ((UniGet 'status') -match '"running": true') { break }
        Start-Sleep 1
    }

    Step "Install $oldVersion while a copy from another folder runs"
    Copy-Item "$Old\bin\IdleTray.exe" "$Work\IdleTray.exe" -Force
    $loose = Start-Process "$Work\IdleTray.exe" -PassThru
    Start-Sleep 3
    $null = UniGet 'package', 'install', '--manager', 'installer', '--id', $id
    Check 'install succeeds' ($LASTEXITCODE -eq 0)
    WaitUntil { (Running).Path -eq $exe }
    Check 'the other copy exited' $loose.HasExited
    Check 'the installed copy runs, alone' ((Running).Count -eq 1 -and (Running)[0].Path -eq $exe) (Running).Path
    Check 'installed version' ((InstalledVersion) -eq $oldVersion) (InstalledVersion)
    Check 'starts at sign-in' ((SignIn) -eq "`"$exe`"") (SignIn)
    Check 'is in the Start menu' (Test-Path $link)
    Check 'no update is offered yet' (-not (Offered $newVersion))

    Step "Update to $newVersion while it runs, with sign-in turned off by the user"
    Remove-ItemProperty $run IdleTray -ErrorAction SilentlyContinue
    if (-not (Test-Path 'HKCU:\Software\IdleTray')) { New-Item 'HKCU:\Software\IdleTray' | Out-Null }
    Set-ItemProperty 'HKCU:\Software\IdleTray' TrayModule Todoist
    $before = (Running).Id
    Publish $New
    Check 'update is offered' (Offered $newVersion)
    $lines = @(Get-Content $log).Count
    $null = UniGet 'package', 'update', '--manager', 'installer', '--id', $id
    Check 'update succeeds' ($LASTEXITCODE -eq 0)
    WaitUntil { (Running).Count -eq 1 }
    Start-Sleep 1
    $entries = @(Get-Content $log | Select-Object -Skip $lines) -match 'Idle Tray: ' -join '; '
    Check 'it exited properly, then started again' ($entries -match "Idle Tray: stopped; .*Idle Tray: started, version $([regex]::Escape($newVersion))") $entries
    Check 'a new copy runs' ((Running).Count -eq 1 -and (Running)[0].Id -ne $before)
    Check 'updated version' ((InstalledVersion) -eq $newVersion) (InstalledVersion)
    Check 'sign-in stays off' ($null -eq (SignIn))
    Check 'settings are kept' ((Get-ItemProperty 'HKCU:\Software\IdleTray').TrayModule -eq 'Todoist')
    Check 'update is not offered again' (-not (Offered $newVersion))

    Step 'Reinstall while it is not running'
    & $exe --quit
    WaitUntil { -not (Running) }
    $setup = Start-Process (Get-Item "$New\IdleTray-*-setup.exe").FullName '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP-' -PassThru -Wait
    Check 'reinstall succeeds' ($setup.ExitCode -eq 0)
    Start-Sleep 2
    Check 'it stays off' (-not (Running))

    Step 'Uninstall while it runs'
    Start-Process $exe
    Set-ItemProperty $run IdleTray "`"$exe`""   # as "Start at sign-in" in the menu does
    Start-Sleep 3
    $null = UniGet 'package', 'uninstall', '--manager', 'installer', '--id', $id
    Check 'uninstall succeeds' ($LASTEXITCODE -eq 0)
    WaitUntil { -not (Test-Path (Split-Path $exe)) }
    Check 'it no longer runs' (-not (Running))
    Check 'nothing is left behind' (-not ((Test-Path (Split-Path $exe)) -or (Test-Path $link) -or (Test-Path $apps) -or (SignIn)))
} finally {
    $server, $uni | Stop-Process -Force -ErrorAction SilentlyContinue
}
if ($failed) { throw "Failed: $($failed -join ', ')" }
Write-Host "`nAll checks passed."
