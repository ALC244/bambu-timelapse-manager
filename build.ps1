[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Release',
    [switch]$SkipTests
)

$ErrorActionPreference = 'Stop'
$projectRoot = $PSScriptRoot
$localDotnet = Join-Path $projectRoot '.tools\dotnet\dotnet.exe'
$dotnetExe = $localDotnet
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_CLI_UI_LANGUAGE = 'en'
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
$env:DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE = '1'
$env:DOTNET_CLI_HOME = Join-Path $projectRoot '.tools\home'

if (-not (Test-Path -LiteralPath $dotnetExe)) {
    $systemDotnet = Get-Command dotnet.exe -ErrorAction SilentlyContinue
    if ($systemDotnet) {
        $sdkVersions = & $systemDotnet.Source --list-sdks
        if ($sdkVersions -match '^10\.') { $dotnetExe = $systemDotnet.Source }
    }
}
if (-not (Test-Path -LiteralPath $dotnetExe)) {
    New-Item -ItemType Directory -Path (Join-Path $projectRoot '.tools') -Force | Out-Null
    $installer = Join-Path $projectRoot '.tools\dotnet-install.ps1'
    Write-Host 'Installing the .NET 10 LTS SDK locally from Microsoft…'
    Invoke-WebRequest -Uri 'https://dot.net/v1/dotnet-install.ps1' -OutFile $installer
    & $installer -Channel 10.0 -Quality GA -InstallDir (Join-Path $projectRoot '.tools\dotnet') -NoPath
    if (-not (Test-Path -LiteralPath $localDotnet)) { throw 'SDK installation failed.' }
    $dotnetExe = $localDotnet
}

function Invoke-ProjectDotnet {
    param([string[]]$DotNetArguments)
    & $dotnetExe @DotNetArguments
    if ($LASTEXITCODE -ne 0) { throw "dotnet command failed: $($DotNetArguments[0]) (code $LASTEXITCODE)." }
}

Push-Location -LiteralPath $projectRoot
try {
    Invoke-ProjectDotnet -DotNetArguments @('restore', 'BambuTimelapseManager.sln', '--configfile', 'NuGet.Config', '--disable-parallel', '-m:1', '--nologo')
    Invoke-ProjectDotnet -DotNetArguments @('build', 'BambuTimelapseManager.sln', '-c', $Configuration, '--no-restore', '--disable-build-servers', '-m:1', '--nologo')
    if (-not $SkipTests) {
        Invoke-ProjectDotnet -DotNetArguments @('test', 'tests\BambuTimelapseManager.Tests\BambuTimelapseManager.Tests.csproj', '-c', $Configuration,
            '--no-build', '--no-restore', '-m:1', '--nologo', '--logger', 'trx;LogFileName=unit-tests.trx', '--results-directory', 'artifacts\tests')
    }
    Invoke-ProjectDotnet -DotNetArguments @('publish', 'src\BambuTimelapseManager.App\BambuTimelapseManager.App.csproj', '-c', $Configuration,
        '-r', 'win-x64', '--self-contained', 'true', '--no-restore', '--disable-build-servers', '-m:1', '--nologo',
        '-p:PublishSingleFile=true', '-p:IncludeNativeLibrariesForSelfExtract=true', '-p:DebugType=embedded', '-o', 'publish')
    Write-Host "Executable ready: $(Join-Path $projectRoot 'publish\BambuTimelapseManager.exe')"
}
finally { Pop-Location }
