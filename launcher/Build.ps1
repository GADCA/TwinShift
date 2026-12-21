param([switch]$Tests, [string]$Icon)
$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (!(Test-Path -LiteralPath $compiler)) { throw 'Install .NET Framework 4.8 (x64) with WPF.' }
$wpf = Join-Path (Split-Path $compiler) WPF
$refs = "/r:$wpf\PresentationFramework.dll","/r:$wpf\PresentationCore.dll","/r:$wpf\WindowsBase.dll",'/r:System.Xaml.dll','/r:System.Web.Extensions.dll','/r:System.Management.dll'
$source = @((Join-Path $PSScriptRoot 'Switch.cs'), (Join-Path $PSScriptRoot 'Picker.cs'))
$opts = @('/target:winexe')
$target = Join-Path $PSScriptRoot 'Switch.exe'
if ($Tests) {
    $target = Join-Path $PSScriptRoot 'PickerTests.exe'
    $source += Join-Path $PSScriptRoot 'PickerTests.cs'
    $opts = @('/target:exe','/main:PickerTests')
}
if ($Icon -and (Test-Path -LiteralPath $Icon)) { $opts += "/win32icon:$Icon" }
& $compiler /nologo /platform:x64 /optimize+ /codepage:65001 "/out:$target" @opts @refs @source
if ($LASTEXITCODE -ne 0) { throw 'Compilation failed. Close TwinShift before rebuilding.' }
