param([switch]$Test, [string[]]$TestExports)
$ErrorActionPreference = 'Stop'
$runtimePath = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if (!(Test-Path "$runtimePath\csc.exe")) { $runtimePath = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319' }
$references = @('System.dll','System.Core.dll','System.Web.Extensions.dll','System.Xaml.dll','System.Xml.dll',
    'System.Windows.Forms.dll','System.IO.Compression.dll','System.IO.Compression.FileSystem.dll',
    'WPF\WindowsBase.dll','WPF\PresentationCore.dll','WPF\PresentationFramework.dll')
$arguments = @('/nologo','/optimize+','/platform:anycpu','/codepage:65001')
foreach ($ref in $references) { $arguments += "/reference:$(Join-Path $runtimePath $ref)" }
$arguments += "/resource:$PSScriptRoot\src\MainWindow.xaml,MainWindow.xaml"
$sources = @(Get-ChildItem -LiteralPath "$PSScriptRoot\src" -Filter '*.cs' | ForEach-Object FullName)
$outDir = Join-Path $PSScriptRoot 'dist'
[void](New-Item -ItemType Directory -Force -Path $outDir)
$program = Join-Path $outDir 'ClaudeArchiveViewer.exe'
& "$runtimePath\csc.exe" @arguments /target:winexe "/out:$program" @sources
if ($LASTEXITCODE) { throw 'Application build failed.' }
if ($Test -or $TestExports) {
    $testExe = Join-Path $outDir 'SmokeTests.exe'
    & "$runtimePath\csc.exe" @arguments /target:exe /main:ClaudeArchiveViewer.SmokeTests "/out:$testExe" @sources "$PSScriptRoot\tests\SmokeTests.cs"
    if ($LASTEXITCODE) { throw 'Test build failed.' }
    & $testExe @TestExports
    if ($LASTEXITCODE) { throw 'Tests failed.' }
}
$release = Join-Path $outDir 'ClaudeArchiveViewer-Windows.zip'
Compress-Archive -LiteralPath $program,"$PSScriptRoot\README.md" -DestinationPath $release -Force
Write-Output $program
Write-Output $release
