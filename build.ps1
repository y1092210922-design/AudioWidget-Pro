$ErrorActionPreference = 'Stop'

$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$fx  = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
$wpf = Join-Path $fx 'WPF'
$wm  = 'C:\Windows\System32\WinMetadata'

$root   = Split-Path -Parent $MyInvocation.MyCommand.Path
$srcDir = Join-Path $root 'src'
$outDir = Join-Path $root 'dist'
if (-not (Test-Path $outDir)) { New-Item -ItemType Directory -Force -Path $outDir | Out-Null }

$outExe = Join-Path $outDir 'AudioWidgetPro.exe'

$sources = @(
    (Join-Path $srcDir 'Models.cs'),
    (Join-Path $srcDir 'IconLibrary.cs'),
    (Join-Path $srcDir 'CoreAudioEngine.cs'),
    (Join-Path $srcDir 'FxSoundBridge.cs'),
    (Join-Path $srcDir 'SystemIntegrations.cs'),
    (Join-Path $srcDir 'BackgroundHunter.cs'),
    (Join-Path $srcDir 'MainWindow.cs'),
    (Join-Path $srcDir 'Program.cs')
)

$refs = @(
    "$wpf\PresentationCore.dll",
    "$wpf\PresentationFramework.dll",
    "$wpf\WindowsBase.dll",
    "$fx\System.Xaml.dll",
    "$fx\System.Core.dll",
    "$fx\System.Drawing.dll",
    "$fx\System.Windows.Forms.dll",
    "$fx\System.Web.Extensions.dll",
    "$fx\System.Runtime.dll",
    "$fx\System.Threading.Tasks.dll",
    "$wm\Windows.Media.winmd",
    "$wm\Windows.Foundation.winmd",
    "$wm\Windows.Storage.winmd"
)

$manifest = Join-Path $srcDir 'app.manifest'
$argsList = @(
    '/nologo',
    '/target:winexe',
    '/platform:x64',
    '/optimize+',
    '/utf8output',
    "/win32manifest:$manifest",
    "/out:$outExe"
)
foreach ($r in $refs) {
    if (Test-Path $r) { $argsList += "/reference:$r" }
}
$argsList += $sources

Write-Host "正在编译 AudioWidgetPro.exe ..."
& $csc @argsList
if ($LASTEXITCODE -ne 0) {
    throw "编译失败，退出码 $LASTEXITCODE"
}

$fi = Get-Item $outExe
Write-Host "编译成功: $($fi.FullName) ($([math]::Round($fi.Length / 1KB, 1)) KB)"
