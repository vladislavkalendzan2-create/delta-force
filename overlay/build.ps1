$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $compiler)) {
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
}
if (-not (Test-Path $compiler)) { throw 'Не найден компилятор .NET Framework (csc.exe).' }
$dist = Join-Path $projectRoot 'dist'
New-Item -ItemType Directory -Force -Path $dist | Out-Null
$outputPath = Join-Path $dist ("DF-Tactical-Overlay-" + (Get-Content (Join-Path $projectRoot VERSION) -Raw).Trim() + ".exe")
$sourceFiles = Get-ChildItem -LiteralPath (Join-Path $projectRoot 'src-1.4.1') -Filter '*.cs' -File |
    ForEach-Object { $_.FullName }
$framework = Split-Path -Parent $compiler
$wpf = Join-Path $framework 'WPF'
$references = @('/reference:System.dll', '/reference:System.Core.dll', '/reference:System.Drawing.dll',
    '/reference:System.Windows.Forms.dll', '/reference:System.Net.Http.dll',
    '/reference:System.Runtime.Serialization.dll', '/reference:System.IO.Compression.dll')
$references += "/reference:$(Join-Path $framework 'System.Xaml.dll')"
$references += '/reference:Microsoft.VisualBasic.dll'
foreach ($name in 'WindowsBase.dll', 'PresentationCore.dll', 'PresentationFramework.dll', 'UIAutomationTypes.dll', 'UIAutomationProvider.dll') {
    $reference = Join-Path $wpf $name
    if (-not (Test-Path -LiteralPath $reference)) { throw "Не найдена библиотека Windows: $reference" }
    $references += "/reference:$reference"
}
$dataPath = Join-Path $projectRoot 'data\index.html'
$uniformPath = Join-Path $projectRoot 'data\uniform.html'
$resources = @("/resource:$dataPath,DFOverlay.index.html", "/resource:$uniformPath,DFOverlay.uniform.html")
$registryPath = Join-Path $projectRoot 'data\callsigns.html'
$resources += "/resource:$registryPath,DFOverlay.callsigns.html"
$staffPath = Join-Path $projectRoot 'data\staff.html'
$resources += "/resource:$staffPath,DFOverlay.staff.html"
$sdk = Join-Path $projectRoot 'vendor\WebView2'
foreach ($name in 'Microsoft.Web.WebView2.Core','Microsoft.Web.WebView2.Wpf') {
    $dll = Join-Path $sdk "$name.dll"
    $references += "/reference:$dll"
    $resources += "/resource:${dll},DFOverlay.$name.dll"
}
foreach ($arch in 'x86','x64','arm64') {
    $dll = Join-Path $sdk "WebView2Loader.$arch.dll"
    $resources += "/resource:${dll},DFOverlay.WebView2Loader.$arch.dll"
}
foreach ($imageName in 'routes', 'tencodes', 'staff', 'uniform') {
    $imagePath = Join-Path $projectRoot "artwork\$imageName.png"
    $resources += "/resource:${imagePath},DFOverlay.${imageName}.png"
}
foreach ($name in 'badge','fort','command') {
    $imagePath = Join-Path $projectRoot "artwork\$name.jpg"
    $resources += "/resource:${imagePath},DFOverlay.${name}.jpg"
}
$iconPath = Join-Path $projectRoot 'artwork\badge.ico'
& $compiler /nologo /codepage:65001 /target:winexe /optimize+ /platform:anycpu "/win32icon:$iconPath" "/out:$outputPath" @resources @references @sourceFiles
if ($LASTEXITCODE -ne 0) { throw "Сборка завершилась с кодом $LASTEXITCODE" }
Write-Host "Собрано: $outputPath"
