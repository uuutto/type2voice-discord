$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$taskDestination = Join-Path $taskRoot '.artifacts\studio-win-x64'
# Publish separately so a preceding test build cannot reuse DLLs with local PDB paths.
$buildRoot = Join-Path $taskRoot '.artifacts\studio-build'
& (Join-Path $PSScriptRoot 'dotnet.ps1') publish (Join-Path $taskRoot 'next\src\Type2Voice.Studio\Type2Voice.Studio.csproj') -c Release --artifacts-path $buildRoot '-p:DebugType=None' '-p:DebugSymbols=false' "-p:PathMap=$taskRoot=/_/Type2Voice" -r win-x64 --self-contained true -o $taskDestination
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
$wv = (Get-Content -LiteralPath (Join-Path $taskDestination 'Type2Voice.deps.json') -Raw | ConvertFrom-Json).libraries.PSObject.Properties.Name |
    Where-Object { $_ -like 'Microsoft.Web.WebView2/*' } | Select-Object -First 1
foreach ($notice in @('LICENSE.txt','NOTICE.txt')) {
    Copy-Item -LiteralPath (Join-Path $taskRoot ('.tools\nuget\' + $wv + '\' + $notice)) -Destination (Join-Path $taskDestination ('licenses\WebView2-' + $notice))
}
foreach ($name in @('Install.cmd','Install.ps1')) {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot $name) -Destination $taskDestination
}
Copy-Item -LiteralPath (Join-Path $taskRoot 'next\STUDIO.md') -Destination (Join-Path $taskDestination 'README.md')
& (Join-Path $taskDestination 'Install.ps1') -CheckOnly
$personal = Get-ChildItem -LiteralPath $taskDestination -File -Recurse -Force | Where-Object {
    $_.Extension -in @('.sqlite3','.f32','.pcmcache','.wav','.mp3','.log','.yaml','.pyc','.pt','.safetensors','.ckpt','.pth','.index','.onnx',
        '.flac','.ogg','.m4a','.aac','.pcm','.key','.pem','.pfx','.env','.db','.yml') -or
    ($_.Extension -eq '.json' -and $_.Name -notin @('Type2Voice.deps.json','Type2Voice.runtimeconfig.json'))
}
if ($personal) { throw 'Unexpected personal files in publish directory. Packaging stopped.' }
Compress-Archive -Path (Join-Path $taskDestination '*') -DestinationPath (Join-Path $taskRoot '.artifacts\Type2Voice-2.1.0-win-x64.zip') -Force
Write-Output (Join-Path $taskRoot '.artifacts\Type2Voice-2.1.0-win-x64.zip')
