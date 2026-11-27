$ErrorActionPreference = 'Stop'
$Root = Split-Path -Parent $MyInvocation.MyCommand.Path
$Src = Join-Path $Root 'JoyRideTurboBuilder.cs'
$Out = Join-Path $Root 'JoyRideTurboBuilder.exe'
$Csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$WpfDir = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF'

$BadgeRes = Join-Path $Root 'powered_by_360sona.png'

& $Csc `
    /nologo `
    /optimize+ `
    /target:winexe `
    /platform:x64 `
    /out:$Out `
    /resource:"$BadgeRes",powered_by_360sona.png `
    /r:System.dll `
    /r:System.Core.dll `
    /r:System.Windows.Forms.dll `
    /r:System.Xaml.dll `
    /r:"$WpfDir\WindowsBase.dll" `
    /r:"$WpfDir\PresentationCore.dll" `
    /r:"$WpfDir\PresentationFramework.dll" `
    $Src

if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
Write-Host "Built: $Out ($((Get-Item $Out).Length) bytes)"
