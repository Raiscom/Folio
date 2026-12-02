# Publishes a new Folio version: version number, signed build, tests, the repository's
# single commit, a tag and a GitHub release with Folio-Setup.exe, Folio.exe and checksums.
#   .\release.ps1 -Version 1.2 -Notes path\to\notes.md
param(
    [Parameter(Mandatory = $true)][ValidatePattern('^\d+\.\d+(\.\d+)?$')][string]$Version,
    [Parameter(Mandatory = $true)][string]$Notes
)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$thumbprint = '8316B91E6074431B3D7E304C499BE87B50394D33'
$repo = 'Raiscom/Folio'
Set-Location $root
$body = [IO.File]::ReadAllText((Resolve-Path $Notes), [Text.Encoding]::UTF8)
if ((git rev-parse --abbrev-ref HEAD) -ne 'main') { throw 'Releases are made from main.' }
if (git tag -l "v$Version") { throw "Tag v$Version already exists." }

# 1. Version number in both programs.
$v = [Version]$Version
$four = '{0}.{1}.{2}.0' -f $v.Major, $v.Minor, [Math]::Max($v.Build, 0)
$file = "$root\src\Version.cs"
$text = [IO.File]::ReadAllText($file) -replace 'AssemblyVersion\("[^"]+"\)', "AssemblyVersion(`"$four`")" -replace 'AssemblyFileVersion\("[^"]+"\)', "AssemblyFileVersion(`"$four`")"
[IO.File]::WriteAllText($file, $text, (New-Object Text.UTF8Encoding $false))

# 2. Signed build. Installed copies accept only files signed with this certificate.
& "$root\build.ps1"
foreach ($name in 'Folio.exe', 'Folio-Setup.exe') {
    if ((Get-AuthenticodeSignature "$root\$name").SignerCertificate.Thumbprint -ne $thumbprint) { throw "$name is not signed with the Folio certificate." }
}

# 3. Tests.
& "$root\tests\run.ps1"
powershell -NoProfile -ExecutionPolicy Bypass -File "$root\tests\install.ps1"
if ($LASTEXITCODE) { throw 'Install test failed.' }

# 4. Checksums for people who download by hand.
$sums = foreach ($name in 'Folio-Setup.exe', 'Folio.exe') { '{0}  {1}' -f (Get-FileHash "$root\$name" -Algorithm SHA256).Hash.ToLower(), $name }
[IO.File]::WriteAllText("$root\SHA256SUMS.txt", ($sums -join "`n") + "`n")

# 5. The repository keeps one commit: amend it, tag, push.
git add -A
git commit --amend --no-edit
git tag -a "v$Version" -m "Folio $Version"
git push --force-with-lease origin main "v$Version"
if ($LASTEXITCODE) { throw 'git push failed.' }

# 6. GitHub release, signed in through Git's stored credential.
# The question goes through a file: PowerShell and .NET may prepend a byte order mark that git rejects.
$ask = [IO.Path]::GetTempFileName()
[IO.File]::WriteAllText($ask, "protocol=https`nhost=github.com`n`n", [Text.Encoding]::ASCII)
try { $credential = cmd /d /c "git credential fill < `"$ask`"" } finally { Remove-Item $ask }
$token = ($credential | Where-Object { $_ -like 'password=*' }) -replace '^password=', ''
if (!$token) { throw 'No GitHub credential: run git push once in a terminal to sign in.' }
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
$headers = @{ Authorization = "Bearer $token"; Accept = 'application/vnd.github+json'; 'User-Agent' = 'Folio-release' }
$json = @{ tag_name = "v$Version"; name = "Folio $Version"; body = $body; make_latest = 'true' } | ConvertTo-Json
$release = Invoke-RestMethod -Method Post -Uri "https://api.github.com/repos/$repo/releases" -Headers $headers `
    -ContentType 'application/json; charset=utf-8' -Body ([Text.Encoding]::UTF8.GetBytes($json))
foreach ($name in 'Folio-Setup.exe', 'Folio.exe', 'SHA256SUMS.txt') {
    $type = if ($name -like '*.txt') { 'text/plain' } else { 'application/octet-stream' }
    Invoke-RestMethod -Method Post -Uri "https://uploads.github.com/repos/$repo/releases/$($release.id)/assets?name=$name" `
        -Headers $headers -ContentType $type -InFile "$root\$name" | Out-Null
}
Write-Output "Published: $($release.html_url)"
