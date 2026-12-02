$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if (!(Test-Path (Join-Path $fx 'csc.exe'))) { $fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319' }
$options = @('/nologo','/target:winexe','/platform:anycpu','/optimize+','/utf8output','/codepage:65001',"/out:$root\Folio.exe","/win32icon:$root\assets\folio.ico","/win32manifest:$root\src\app.manifest")
foreach ($name in 'PresentationFramework','PresentationCore','WindowsBase','ReachFramework','System.Printing') {
    $options += "/reference:$fx\WPF\$name.dll"
}
$options += '/reference:System.Xaml.dll'
foreach ($dll in Get-ChildItem -LiteralPath "$root\vendor" -Filter '*.dll') {
    $options += "/reference:$($dll.FullName)", "/resource:$($dll.FullName),$($dll.Name)"
}
foreach ($asset in 'Shell.xaml','Theme.xaml','welcome.md','syntax.md','keys.md','lake.jpg','folio.ico','Markdig-LICENSE.txt','System-LICENSE.txt') {
    $dir = if ($asset -like '*.xaml') {'src'} elseif ($asset -like '*LICENSE.txt') {'vendor'} else {'assets'}
    $options += "/resource:$root\$dir\$asset,$asset"
}
$options += "/resource:$root\LICENSE,Folio-LICENSE.txt"
$sources = (Get-ChildItem -LiteralPath "$root\src" -Filter '*.cs').FullName
& "$fx\csc.exe" @options @sources
if ($LASTEXITCODE -ne 0) { throw "Compiler exit code $LASTEXITCODE" }
Get-Item -LiteralPath "$root\Folio.exe" | Select-Object FullName,Length
