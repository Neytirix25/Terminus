param([string]$dist = (Join-Path $PSScriptRoot "dist"), [string]$define = "", [string]$extra = "")
# Builds dist\Terminus.exe with the C# compiler that comes with Windows. Nothing to install.
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot

$fw = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
New-Item -ItemType Directory -Force $dist | Out-Null
& "$fw\csc.exe" /nologo /target:winexe /optimize+ /platform:anycpu "/define:RELEASE$define" "/out:$dist\Terminus.exe" "/win32icon:$here\res\terminus.ico" `
    "/resource:$here\Launcher.xaml,Launcher.xaml" "/resource:$here\res\land.jpg,land.jpg" "/resource:$here\res\king.jpg,king.jpg" `
    "/resource:$here\res\wordmark.png,wordmark.png" "/resource:$here\res\icon.png,icon.png" `
    "/lib:$fw\WPF" /r:PresentationFramework.dll /r:PresentationCore.dll /r:WindowsBase.dll /r:System.Xaml.dll /r:System.Windows.Forms.dll /r:System.dll /r:System.Web.Extensions.dll `
    "$here\Launcher.cs" $(if ($extra) { $extra; "/main:Tests" })
if ($LASTEXITCODE -ne 0) { throw 'The build failed.' }
if (-not (Test-Path "$dist\Terminus.ini")) { Copy-Item "$here\Terminus.ini" "$dist\Terminus.ini" }
"Built $dist\Terminus.exe"
