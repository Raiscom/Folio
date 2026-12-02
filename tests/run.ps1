$ErrorActionPreference = 'Stop'
$dir = (New-Item -Type Directory -Path (Join-Path $env:TEMP ('folio-test-' + [Guid]::NewGuid().ToString('N')))).FullName
$fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$refs = foreach ($name in 'PresentationCore','PresentationFramework','WindowsBase') { "/r:$fx\WPF\$name.dll" }
Copy-Item (Join-Path $PSScriptRoot '..\Folio.exe') $dir
& "$fx\csc.exe" /nologo /codepage:65001 /r:System.Xaml.dll @refs "/out:$dir\check.exe" "$PSScriptRoot\Smoke.cs"
if ($LASTEXITCODE) { throw 'Test compilation failed' }
Push-Location $dir
try {
    Write-Output $dir
    & '.\check.exe'
    if ($LASTEXITCODE) { throw 'GUI check failed' }
} finally { Pop-Location }
