$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
# Folio's own code-signing certificate (Updates.cs accepts only updates signed with it).
$thumbprint = '8316B91E6074431B3D7E304C499BE87B50394D33'
$fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if (!(Test-Path (Join-Path $fx 'csc.exe'))) { $fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319' }

function Compile($out, $sources, $extra) {
    $options = @('/nologo','/target:winexe','/platform:anycpu','/optimize+','/utf8output','/codepage:65001',"/out:$out","/win32icon:$root\assets\folio.ico","/win32manifest:$root\src\app.manifest")
    foreach ($name in 'PresentationFramework','PresentationCore','WindowsBase','ReachFramework','System.Printing') {
        $options += "/reference:$fx\WPF\$name.dll"
    }
    $options += '/reference:System.Xaml.dll', '/reference:System.Web.Extensions.dll'
    & "$fx\csc.exe" @options @extra @sources
    if ($LASTEXITCODE -ne 0) { throw "Compiler exit code $LASTEXITCODE" }
}

function Sign($file) {
    $cert = Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert | Where-Object Thumbprint -eq $thumbprint
    if (!$cert) { Write-Warning "Folio signing certificate not found: $(Split-Path -Leaf $file) is NOT signed."; return }
    # The timestamp keeps the signature valid after the certificate expires.
    $result = Set-AuthenticodeSignature -FilePath $file -Certificate $cert -HashAlgorithm SHA256 -TimestampServer 'http://timestamp.digicert.com' -ErrorAction SilentlyContinue
    if (!$result -or !$result.SignerCertificate) {
        Write-Warning 'Timestamp server unavailable: signing without a timestamp.'
        $result = Set-AuthenticodeSignature -FilePath $file -Certificate $cert -HashAlgorithm SHA256
    }
    if ($result.SignerCertificate.Thumbprint -ne $thumbprint) { throw "Signing failed: $file" }
}

$extra = @()
foreach ($dll in Get-ChildItem -LiteralPath "$root\vendor" -Filter '*.dll') {
    $extra += "/reference:$($dll.FullName)", "/resource:$($dll.FullName),$($dll.Name)"
}
foreach ($asset in 'Shell.xaml','Theme.xaml','welcome.md','syntax.md','keys.md','lake.jpg','folio.ico','Markdig-LICENSE.txt','System-LICENSE.txt') {
    $dir = if ($asset -like '*.xaml') {'src'} elseif ($asset -like '*LICENSE.txt') {'vendor'} else {'assets'}
    $extra += "/resource:$root\$dir\$asset,$asset"
}
$extra += "/resource:$root\LICENSE,Folio-LICENSE.txt"
Compile "$root\Folio.exe" (Get-ChildItem -LiteralPath "$root\src" -Filter '*.cs').FullName $extra
Sign "$root\Folio.exe"

# The installer carries the signed Folio.exe inside.
$setupSources = @((Get-ChildItem -LiteralPath "$root\setup" -Filter '*.cs').FullName) + "$root\src\Install.cs", "$root\src\Version.cs"
Compile "$root\Folio-Setup.exe" $setupSources @("/resource:$root\Folio.exe,Folio.exe", "/resource:$root\assets\folio.ico,folio.ico")
Sign "$root\Folio-Setup.exe"

Get-Item -LiteralPath "$root\Folio.exe", "$root\Folio-Setup.exe" | Select-Object Name,Length
