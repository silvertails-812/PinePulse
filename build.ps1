# PinePulse build: src\*.cs -> PinePulse.exe   (usage: powershell -File build.ps1 [-Out path])
param([string]$Out = '')
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
if ($Out -eq '') { $Out = "$root\PinePulse.exe" }
New-Item -ItemType Directory -Force (Split-Path $Out -Parent) | Out-Null
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"; $wpf = "$fw\WPF"
$args2 = @('/nologo', '/target:winexe', '/optimize+', '/platform:x64', '/nowarn:618,168,219', "/out:$Out",
  "/r:$wpf\PresentationCore.dll", "/r:$wpf\PresentationFramework.dll", "/r:$wpf\WindowsBase.dll",
  '/r:System.Xaml.dll', '/r:System.Windows.Forms.dll', '/r:System.Drawing.dll', '/r:System.Management.dll', '/r:Microsoft.CSharp.dll', '/r:System.Core.dll')
$args2 += "/win32manifest:$root\app.manifest"
if (Test-Path "$root\assets\PinePulse.ico") { $args2 += "/win32icon:$root\assets\PinePulse.ico" }
$args2 += (Get-ChildItem "$root\src\*.cs" | ForEach-Object { $_.FullName })
& "$fw\csc.exe" @args2
exit $LASTEXITCODE
