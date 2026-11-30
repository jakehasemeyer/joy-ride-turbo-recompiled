param(
    [string]$OutPath = ""
)
$ErrorActionPreference = 'Stop'
$Root = Split-Path -Parent $MyInvocation.MyCommand.Path
$Src = Join-Path $Root 'JoyRideTurboBuilder.cs'
$Out = if ([string]::IsNullOrWhiteSpace($OutPath)) { Join-Path $Root 'JoyRideTurboBuilder.exe' } else { $OutPath }
$Csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$WpfDir = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF'

$BadgeRes = Join-Path $Root 'powered_by_360sona.png'
$AssetsDir = Join-Path $Root 'assets'
$BackdropRes = Join-Path $AssetsDir 'menu_backdrop.png'
$RibbonRes = Join-Path $AssetsDir 'ribbon_active.png'
$BtnARes = Join-Path $AssetsDir 'btn_a.png'
$BtnBRes = Join-Path $AssetsDir 'btn_b.png'
$IconIcoRes = Join-Path $AssetsDir 'app_icon.ico'
$IconPngRes = Join-Path $AssetsDir 'app_icon.png'

& $Csc `
    /nologo `
    /optimize+ `
    /target:winexe `
    /platform:x64 `
    /win32icon:"$IconIcoRes" `
    /out:$Out `
    /resource:"$BadgeRes",powered_by_360sona.png `
    /resource:"$BackdropRes",menu_backdrop.png `
    /resource:"$RibbonRes",ribbon_active.png `
    /resource:"$BtnARes",btn_a.png `
    /resource:"$BtnBRes",btn_b.png `
    /resource:"$IconIcoRes",app_icon.ico `
    /resource:"$IconPngRes",app_icon.png `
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
