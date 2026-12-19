param([switch]$Hardware, [string]$Device = 'CABLE Input')
$ErrorActionPreference = 'Stop'
$taskNext = Split-Path -Parent $PSScriptRoot
$taskDotnet = Join-Path $PSScriptRoot 'dotnet.ps1'
& $taskDotnet build (Join-Path $taskNext 'Type2Voice.slnx') -c Release
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
& $taskDotnet test (Join-Path $taskNext 'Type2Voice.slnx') -c Release --no-build --no-restore --logger 'console;verbosity=minimal'
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
if ($Hardware) {
    & $taskDotnet run --project (Join-Path $taskNext 'src\Type2Voice.Cli') -c Release --no-build -- hardware-check --device $Device
    exit $LASTEXITCODE
}
