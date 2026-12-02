$ErrorActionPreference = 'Stop'
$dir = (New-Item -Type Directory -Path (Join-Path $env:TEMP ('folio-test-' + [Guid]::NewGuid().ToString('N')))).FullName
$fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$refs = foreach ($name in 'PresentationCore','PresentationFramework','WindowsBase') { "/r:$fx\WPF\$name.dll" }
Copy-Item (Join-Path $PSScriptRoot '..\Folio.exe') $dir
& "$fx\csc.exe" /nologo /codepage:65001 /r:System.Xaml.dll @refs "/out:$dir\check.exe" "$PSScriptRoot\Smoke.cs"
if ($LASTEXITCODE) { throw 'Test compilation failed' }
# Two parts, each with a fresh Folio in a folder of its own. One after the other: they
# share the desktop, and a window opening in one would close the menus of the other.
$themes = (New-Item -Type Directory "$dir\themes").FullName
Copy-Item "$dir\Folio.exe", "$dir\check.exe" $themes
Write-Output $dir
$failed = $false
foreach ($part in @{ Folder = $dir; Name = 'main' }, @{ Folder = $themes; Name = 'themes' }) {
    Push-Location $part.Folder
    try { & '.\check.exe' $part.Name; if ($LASTEXITCODE) { $failed = $true } } finally { Pop-Location }
}
if ($failed) { throw 'GUI check failed' }
