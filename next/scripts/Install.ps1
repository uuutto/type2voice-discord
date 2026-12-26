param([switch]$NoLaunch, [switch]$CheckOnly)
$ErrorActionPreference = 'Stop'
$program = 'Type2Voice.exe'
$target = Join-Path $env:LOCALAPPDATA 'Programs\Type2Voice\Studio'
$path = Join-Path $target $program
$desktop = [Environment]::GetFolderPath('DesktopDirectory')
$shell = New-Object -ComObject WScript.Shell
$shortcut = $shell.CreateShortcut((Join-Path $desktop 'Type2Voice.lnk'))
foreach ($name in @($program, 'ui\index.html', 'WebView2Loader.dll', 'local\voxcpm_worker.py', 'ui\sovits.js', 'local\sovits_worker.py')) {
    if (-not (Test-Path -LiteralPath (Join-Path $PSScriptRoot $name) -PathType Leaf)) {
        throw 'Extract the entire ZIP before installing.'
    }
}
if ($CheckOnly) { Write-Output 'Installer preflight passed.'; return }
if ($PSScriptRoot -ne $target) {
    if (Get-Process -Name Type2Voice -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $path }) {
        throw 'Exit Type2Voice from its tray menu before updating.'
    }
    New-Item -ItemType Directory -Path $target -Force | Out-Null
    foreach ($item in Get-ChildItem -LiteralPath $PSScriptRoot) {
        if ($item.PSIsContainer -and $item.Name -notmatch '^(ui|local|licenses|runtimes|[a-z]{2}(-[A-Za-z]{2,4})?)$') { continue }
        if (-not $item.PSIsContainer -and $item.Extension -notin '.exe','.dll','.json','.ico','.txt','.md','.xml','.dat','.pdb','.cmd','.ps1') { continue }
        Copy-Item -LiteralPath $item.FullName -Destination $target -Recurse -Force
    }
}
$shortcut.TargetPath = $path
$shortcut.WorkingDirectory = $target
$shortcut.IconLocation = "$path,0"
$shortcut.Save()
if (-not $NoLaunch) { Start-Process -FilePath $path -WorkingDirectory $target }
