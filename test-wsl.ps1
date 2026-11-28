[CmdletBinding()]
param([string]$Distribution = 'Debian', [string]$User = '')
$ErrorActionPreference = 'Stop'
$wslArguments = @('--distribution', $Distribution)
if ($User) { $wslArguments += @('--user', $User) }
$linuxProjectPath = & wsl.exe @wslArguments --exec wslpath -a $PSScriptRoot
if ($LASTEXITCODE -ne 0) { throw 'Impossible de convertir le chemin du dépôt pour WSL.' }
$linuxProjectPath = ($linuxProjectPath -join '').Trim()
& wsl.exe @wslArguments --exec python3 "$linuxProjectPath/tests/bridge_tests.py" "$linuxProjectPath/src/BambuTimelapseManager.Core/Scripts/bridge.py"
if ($LASTEXITCODE -ne 0) { throw 'Les tests Python ont échoué.' }
