$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$taskSdk = Join-Path $taskRoot '.tools\sdk\dotnet.exe'
if (-not (Test-Path -LiteralPath $taskSdk)) { $taskSdk = 'dotnet' }
$env:DOTNET_CLI_HOME = Join-Path $taskRoot '.tools\dotnet-home'
$env:NUGET_PACKAGES = Join-Path $taskRoot '.tools\nuget'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
& $taskSdk @args
exit $LASTEXITCODE
