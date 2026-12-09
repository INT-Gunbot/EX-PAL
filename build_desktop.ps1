$ErrorActionPreference = 'Stop'
if ($PSVersionTable.PSEdition -eq 'Core') {
    $windowsPowerShell = Join-Path $env:WINDIR 'System32\WindowsPowerShell\v1.0\powershell.exe'
    if (!(Test-Path -LiteralPath $windowsPowerShell)) { throw 'Windows PowerShell 5.1 is required to run the .NET Framework compiler.' }
    & $windowsPowerShell -NoProfile -ExecutionPolicy Bypass -File $PSCommandPath
    exit $LASTEXITCODE
}

$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$winmd = Join-Path $env:WINDIR 'System32\WinMetadata'
$desktop = Join-Path $PSScriptRoot 'desktop'
$refs = @('WindowsBase.dll', 'PresentationCore.dll', 'PresentationFramework.dll') |
    ForEach-Object { Join-Path $framework "WPF\$_" }
$refs += @('System.Xaml.dll','System.Net.Http.dll','System.Web.Extensions.dll','System.Security.dll','System.Runtime.WindowsRuntime.dll','Microsoft.CSharp.dll') |
    ForEach-Object { Join-Path $framework $_ }
# Speech can reside in the Windows Framework GAC instead of the Framework directory.
$speech = [Reflection.Assembly]::Load('System.Speech, Version=4.0.0.0, Culture=neutral, PublicKeyToken=31bf3856ad364e35')
$refs += $speech.Location
$refs += [Reflection.Assembly]::Load('System.Runtime, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b03f5f7f11d50a3a').Location
$refs += @('Windows.Foundation.winmd','Windows.Media.winmd','Windows.Storage.winmd') | ForEach-Object { Join-Path $winmd $_ }
$sources = @(Get-ChildItem -LiteralPath $desktop -Filter '*.cs' | Select-Object -ExpandProperty FullName)
$compile = @('/nologo','/target:winexe','/platform:x64','/optimize+','/unsafe','/codepage:65001',
    ('/win32icon:' + (Join-Path $desktop 'pal.ico')),
    ('/resource:' + (Join-Path $desktop 'pal.ico') + ',PalIcon'),
    ('/out:' + (Join-Path $desktop 'EX-PAL.exe'))) +
    @($refs | ForEach-Object { '/reference:' + $_ }) + $sources
& (Join-Path $framework 'csc.exe') @compile
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
