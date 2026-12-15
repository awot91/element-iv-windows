<#
.SYNOPSIS
Installs Element IV with its installer, checks what Windows got, uninstalls it and checks what is
left. CI runs it after building the installer.

.DESCRIPTION
It installs for the current user, so on a PC of your own run it only where Element IV is not
installed; it refuses otherwise. A "Start with Windows" entry that was there before is put back,
and the settings are not touched.

.EXAMPLE
./packaging/Test-Installer.ps1 -Setup release/ElementIV-0.4.2-setup.exe -Version 0.4.2
#>
param(
    [Parameter(Mandatory)] [string] $Setup,
    [Parameter(Mandatory)] [string] $Version
)
$ErrorActionPreference = 'Stop'

$appId = '{10EF95B5-5115-4748-B3A4-00BAE20D666E}_is1'           # AppId in ElementIV.iss
$dir = Join-Path $env:LOCALAPPDATA 'Programs\Element IV'
$exe = Join-Path $dir 'ElementIV.exe'
$startMenu = Join-Path ([Environment]::GetFolderPath('Programs')) 'Element IV.lnk'
$desktop = Join-Path ([Environment]::GetFolderPath('Desktop')) 'Element IV.lnk'
$uninstallKey = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\$appId"
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$settings = Join-Path $env:LOCALAPPDATA 'ElementIV'
$marker = Join-Path $settings 'left-by-the-installer-test.txt'
$log = Join-Path ([IO.Path]::GetTempPath()) 'element-iv-setup.log'

function Check([bool] $ok, [string] $what) {
    if (-not $ok) { throw "FAILED: $what" }
    Write-Host "ok  $what"
}

function Get-RunEntry {
    (Get-ItemProperty -Path $runKey -Name ElementIV -ErrorAction SilentlyContinue).ElementIV
}

# The Run key need not exist yet on a fresh account. (New-Item -Force would empty one that does.)
function Set-RunEntry([string] $command) {
    if (-not (Test-Path $runKey)) { New-Item -Path $runKey | Out-Null }
    Set-ItemProperty -Path $runKey -Name ElementIV -Value $command
}

# The exit code of a run of the installer that nobody sees; one that hangs counts as a failure.
function Install {
    $process = Start-Process -FilePath $Setup -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/LOG=`"$log`"" -PassThru
    $null = $process.Handle                                       # Windows PowerShell needs it to read the exit code later
    if (-not $process.WaitForExit(120000)) {
        $process.Kill()
        throw 'FAILED: the installer did not finish within two minutes'
    }
    return $process.ExitCode
}

function Uninstall {
    $process = Start-Process -FilePath (Join-Path $dir 'unins000.exe') -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART' -PassThru -Wait
    Check ($process.ExitCode -eq 0) 'the uninstaller starts'
    # It hands over to a copy of itself in the temp folder and returns at once; the copy does the work.
    $deadline = (Get-Date).AddMinutes(1)
    while ((Test-Path $dir) -or (Test-Path $uninstallKey)) {
        if ((Get-Date) -gt $deadline) { throw 'FAILED: the uninstaller did not finish within a minute' }
        Start-Sleep -Milliseconds 250
    }
}

if (Test-Path $uninstallKey) { throw 'Element IV is installed on this PC: uninstall it first, then run this again.' }
$runBefore = Get-RunEntry
$settingsBefore = Test-Path $settings
$mutex = $null
try {
    # 1. While the app runs it holds this lock (SingleInstance.cs); the installer then stops instead of replacing it.
    $mutex = New-Object System.Threading.Mutex($true, 'Local\ElementIV.App')
    $code = Install
    Check ($code -ne 0) "the installer does not go on while the app runs (exit code $code)"
    Check (-not (Test-Path $exe)) 'nothing was installed while the app ran'
    $mutex.ReleaseMutex(); $mutex.Dispose(); $mutex = $null

    # 2. Installing.
    $code = Install
    Check ($code -eq 0) "the installer finishes (exit code $code)"
    Check (Test-Path $exe) 'the app is in %LocalAppData%\Programs\Element IV'
    Check ((Get-Item $exe).VersionInfo.ProductVersion -like "$Version*") "the installed app is version $Version"
    Check (Test-Path $startMenu) 'the Start menu has an Element IV entry'
    Check (-not (Test-Path $desktop)) 'there is no desktop shortcut unless it was asked for'
    $entry = Get-ItemProperty -Path $uninstallKey
    Check ($entry.DisplayName -eq 'Element IV') 'Windows lists the app as "Element IV"'
    Check ($entry.DisplayVersion -eq $Version) "Windows lists version $Version"
    Check ($null -eq $entry.PSObject.Properties['Publisher']) 'Windows lists no publisher'
    Check ($entry.DisplayIcon -like '*\ElementIV.exe') 'Windows shows the app''s own icon'
    Check ((Get-RunEntry) -eq $runBefore) 'installing leaves Start with Windows as it was'

    # 3. Installing over the installed copy, as a newer version does.
    $code = Install
    Check ($code -eq 0) "installing over the installed copy finishes (exit code $code)"
    Check (Test-Path $exe) 'the app is still there'

    # 4. Uninstalling, with Start with Windows on for this copy and settings in place.
    Set-RunEntry "`"$exe`""
    New-Item -ItemType Directory -Force -Path $settings | Out-Null
    Set-Content -Path $marker -Value 'Left by Test-Installer.ps1; it deletes this file when it is done.'
    Uninstall
    Check (-not (Test-Path $dir)) 'the app''s folder is gone'
    Check (-not (Test-Path $startMenu)) 'the Start menu entry is gone'
    Check ($null -eq (Get-RunEntry)) 'the Start with Windows entry of the installed copy is gone'
    Check (Test-Path $marker) 'settings, modes and logs are kept'

    # 5. A Start with Windows entry of another copy, such as one from the zip, is left alone.
    $code = Install
    Check ($code -eq 0) "installing once more finishes (exit code $code)"
    $other = '"C:\Somewhere else\ElementIV.exe"'
    Set-RunEntry $other
    Uninstall
    Check ((Get-RunEntry) -eq $other) 'a Start with Windows entry of another copy is left alone'
}
finally {
    if ($mutex) { $mutex.ReleaseMutex(); $mutex.Dispose() }
    if ($null -eq $runBefore) { Remove-ItemProperty -Path $runKey -Name ElementIV -ErrorAction SilentlyContinue }
    else { Set-ItemProperty -Path $runKey -Name ElementIV -Value $runBefore }
    Remove-Item -Path $marker -ErrorAction SilentlyContinue
    if (-not $settingsBefore) { Remove-Item -Path $settings -Recurse -ErrorAction SilentlyContinue }
}
Write-Host 'The installer works: it refused while the app ran, installed, updated in place and uninstalled.'
