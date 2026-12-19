# Builds Linguix.exe using the C# compiler that ships with Windows (no SDK needed).
$ErrorActionPreference = 'Stop'
$fw  = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$wpf = "$fw\WPF"
$wm  = "$env:WINDIR\System32\WinMetadata"          # Windows Runtime APIs (OCR)
$speech = "$env:WINDIR\Microsoft.NET\assembly\GAC_MSIL\System.Speech\v4.0_4.0.0.0__31bf3856ad364e35\System.Speech.dll"
$out = Join-Path $PSScriptRoot 'Linguix.exe'
$src = Get-ChildItem (Join-Path $PSScriptRoot 'src') -Filter *.cs | ForEach-Object { $_.FullName }

& "$fw\csc.exe" /nologo /target:winexe /optimize+ /codepage:65001 "/out:$out" `
    "/reference:$wpf\PresentationFramework.dll" "/reference:$wpf\PresentationCore.dll" `
    "/reference:$wpf\WindowsBase.dll" "/reference:$fw\System.Xaml.dll" "/reference:$fw\System.Runtime.dll" `
    /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Web.Extensions.dll `
    /reference:System.Core.dll "/reference:$speech" `
    "/reference:$wm\Windows.Foundation.winmd" "/reference:$wm\Windows.Media.winmd" "/reference:$wm\Windows.Graphics.winmd" `
    "/reference:$wm\Windows.Storage.winmd" "/reference:$wm\Windows.Globalization.winmd" `
    "/win32icon:$PSScriptRoot\assets\linguix.ico" "/resource:$PSScriptRoot\assets\linguix-128.png,Linguix.logo.png" `
    $src
if ($LASTEXITCODE -ne 0) { throw "Build failed" }
"Built: $out  ($([math]::Round((Get-Item $out).Length / 1KB)) KB)"
