[CmdletBinding()]
param([string]$ExecutablePath = (Join-Path $PSScriptRoot 'publish\BambuTimelapseManager.exe'))
$ErrorActionPreference = 'Stop'
$targetPath = (Resolve-Path -LiteralPath $ExecutablePath).Path
if ([IO.Path]::GetExtension($targetPath) -ne '.exe') { throw 'Choose the application executable.' }
$desktopPath = [Environment]::GetFolderPath([Environment+SpecialFolder]::DesktopDirectory)
if (-not (Test-Path -LiteralPath $desktopPath -PathType Container)) { throw 'The current user desktop is unavailable.' }
$shortcutPath = Join-Path $desktopPath 'Bambu Timelapse Manager.lnk'
$shell = New-Object -ComObject WScript.Shell
try {
    $shortcut = $shell.CreateShortcut($shortcutPath)
    if ((Test-Path -LiteralPath $shortcutPath) -and $shortcut.TargetPath -ne $targetPath) {
        throw 'A desktop shortcut with this name already points to another location. Keep it or rename it before creating a new one.'
    }
    $shortcut.TargetPath = $targetPath
    $shortcut.Arguments = ''
    $shortcut.WindowStyle = 1
    $shortcut.WorkingDirectory = Split-Path -Parent $targetPath
    $shortcut.IconLocation = "$targetPath,0"
    $shortcut.Description = 'Manage Bambu Lab timelapse sync, storage and live logs.'
    $shortcut.Save()
    Write-Host "Desktop shortcut created: $shortcutPath"
}
finally { [void][Runtime.InteropServices.Marshal]::ReleaseComObject($shell) }
