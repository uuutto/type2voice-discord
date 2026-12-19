$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$taskDestination = Join-Path $taskRoot '.artifacts\core-win-x64'
& (Join-Path $PSScriptRoot 'dotnet.ps1') publish (Join-Path $taskRoot 'next\src\Type2Voice.Cli\Type2Voice.Cli.csproj') -c Release -r win-x64 --self-contained true -o $taskDestination
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
New-Item -ItemType Directory -Path (Join-Path $taskDestination 'licenses') -Force | Out-Null
Get-ChildItem -Path (Join-Path $taskRoot '.tools\nuget\naudio*\2.2.1\license.txt') -ErrorAction SilentlyContinue | ForEach-Object {
    $taskPackageName = Split-Path -Leaf (Split-Path -Parent $_.DirectoryName)
    Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $taskDestination ('licenses\' + $taskPackageName + '.txt'))
}
$taskRuntimeConfig = Get-Content -LiteralPath (Join-Path $taskDestination 'Type2Voice.Cli.runtimeconfig.json') -Raw | ConvertFrom-Json
$taskRuntimeVersion = ($taskRuntimeConfig.runtimeOptions.includedFrameworks | Where-Object name -eq 'Microsoft.NETCore.App' | Select-Object -First 1).version
$taskRuntime = Join-Path $taskRoot ('.tools\nuget\microsoft.netcore.app.runtime.win-x64\' + $taskRuntimeVersion)
foreach ($taskNotice in @('LICENSE.TXT','THIRD-PARTY-NOTICES.TXT')) {
    if (Test-Path -LiteralPath (Join-Path $taskRuntime $taskNotice)) {
        Copy-Item -LiteralPath (Join-Path $taskRuntime $taskNotice) -Destination (Join-Path $taskDestination ('licenses\dotnet-' + $taskNotice))
    }
}
Copy-Item -LiteralPath (Join-Path $taskRoot 'next\README.md') -Destination (Join-Path $taskDestination 'README.md')
Compress-Archive -Path (Join-Path $taskDestination '*') -DestinationPath (Join-Path $taskRoot '.artifacts\Type2Voice-Core-win-x64.zip') -Force
Write-Output (Join-Path $taskRoot '.artifacts\Type2Voice-Core-win-x64.zip')
