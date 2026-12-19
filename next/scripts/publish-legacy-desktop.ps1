$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$taskDestination = Join-Path $taskRoot '.artifacts\desktop-win-x64'
& (Join-Path $PSScriptRoot 'dotnet.ps1') publish (Join-Path $taskRoot 'next\src\Type2Voice.Desktop\Type2Voice.Desktop.csproj') -c Release -r win-x64 --self-contained true -o $taskDestination
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
New-Item -ItemType Directory -Path (Join-Path $taskDestination 'licenses') -Force | Out-Null
Get-ChildItem -Path (Join-Path $taskRoot '.tools\nuget\naudio*\2.2.1\license.txt') -ErrorAction SilentlyContinue | ForEach-Object {
    $taskPackageName = Split-Path -Leaf (Split-Path -Parent $_.DirectoryName)
    Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $taskDestination ('licenses\' + $taskPackageName + '.txt'))
}
$taskConfig = Get-Content -LiteralPath (Join-Path $taskDestination 'Type2Voice.runtimeconfig.json') -Raw | ConvertFrom-Json
foreach ($taskFramework in $taskConfig.runtimeOptions.includedFrameworks) {
    $taskPackage = $taskFramework.name.ToLowerInvariant() + '.runtime.win-x64'
    $taskRuntime = Join-Path $taskRoot ('.tools\nuget\' + $taskPackage + '\' + $taskFramework.version)
    foreach ($taskNotice in @('LICENSE', 'LICENSE.TXT', 'THIRD-PARTY-NOTICES.TXT')) {
        if (Test-Path -LiteralPath (Join-Path $taskRuntime $taskNotice)) {
            Copy-Item -LiteralPath (Join-Path $taskRuntime $taskNotice) -Destination (Join-Path $taskDestination ('licenses\' + $taskFramework.name + '-' + $taskNotice))
        }
    }
}
Copy-Item -LiteralPath (Join-Path $taskRoot 'next\DESKTOP.md') -Destination (Join-Path $taskDestination 'README.md')
Compress-Archive -Path (Join-Path $taskDestination '*') -DestinationPath (Join-Path $taskRoot '.artifacts\Type2Voice-Desktop-win-x64.zip') -Force
Write-Output (Join-Path $taskRoot '.artifacts\Type2Voice-Desktop-win-x64.zip')
