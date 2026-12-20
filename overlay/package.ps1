#Requires -Version 7.0
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
$v = (Get-Content VERSION -Raw).Trim()
if ($v -notmatch '^\d+\.\d+\.\d+$') { throw 'Invalid version' }
$base = "DF-Tactical-Overlay-$v"
$stage = Join-Path $PSScriptRoot ('dist/stage-' + [guid]::NewGuid())
New-Item -ItemType Directory -Path "$stage/Windows","$stage/Source" -Force | Out-Null
if (Test-Path ../index.html) { Copy-Item -LiteralPath ../index.html -Destination data/index.html }
if (!(Test-Path artwork) -or !(Test-Path vendor)) {
    $old = "$stage/assets.zip"
    Invoke-WebRequest 'https://github.com/vladislavkalendzan2-create/delta-force/releases/download/overlay-v1.4.14/DF-Tactical-Overlay-1.4.14-Source.zip' -OutFile $old
    if ((Get-FileHash $old).Hash -ne '1B53896DBA5A056805EB03D540FBFA4A4854F46263C58633F90DB77B7F897D1D') { throw 'Asset digest mismatch' }
    Expand-Archive -LiteralPath $old -DestinationPath "$stage/original"
    $root = (Get-ChildItem "$stage/original" -Recurse -Filter badge.ico -File | Select-Object -First 1).Directory.Parent.FullName
    foreach ($dir in 'artwork','vendor') {
        if (!(Test-Path $dir)) { Copy-Item -LiteralPath "$root/$dir" -Destination $PSScriptRoot -Recurse }
    }
}
& ./build.ps1
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (!(Test-Path $compiler)) { $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
& $compiler /nologo /codepage:65001 /target:exe "/out:$stage/Tests.exe" Tests.cs
if ($LASTEXITCODE) { throw 'Test compilation failed' }
& "$stage/Tests.exe" "$PSScriptRoot/dist/$base.exe" $v
if ($LASTEXITCODE) { throw 'Tests failed' }
Copy-Item -LiteralPath "dist/$base.exe","README.md","vendor/WebView2/LICENSE.txt","vendor/WebView2/NOTICE.txt" -Destination "$stage/Windows"
Copy-Item -LiteralPath 'artwork','vendor','data','src-1.4.1','build.ps1','Tests.cs','package.ps1','README.md','RELEASE.md','VERSION' -Destination "$stage/Source" -Recurse
foreach ($flavor in 'Source','Windows') {
    $name = "$base-$flavor.zip"
    [IO.Compression.ZipFile]::CreateFromDirectory("$stage/$flavor","$stage/$name")
    Copy-Item -LiteralPath "$stage/$name" -Destination dist
    Get-FileHash "dist/$name"
}
