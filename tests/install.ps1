# Installer, single window, self-update and uninstall, end to end, in a sandbox:
# the folder and the registry keys are redirected, nothing touches the real installation.
# The signature check itself is covered by Smoke.cs.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$thumbprint = '8316B91E6074431B3D7E304C499BE87B50394D33'
$id = [Guid]::NewGuid().ToString('N')
$dir = (New-Item -Type Directory (Join-Path $env:TEMP "folio-install-$id")).FullName
$reg = "HKCU:\Software\FolioTest-$id"
$saved = @{}
$vars = @{ FOLIO_INSTALL_ROOT = $dir; FOLIO_REGISTRY_ROOT = "Software\FolioTest-$id"; FOLIO_INSTANCE = "install-$id"; FOLIO_SETTINGS = "$dir\settings.ini" }
foreach ($name in @($vars.Keys) + @('FOLIO_UPDATE_URL', 'FOLIO_VERSION')) { $saved[$name] = [Environment]::GetEnvironmentVariable($name) }
foreach ($name in $vars.Keys) { [Environment]::SetEnvironmentVariable($name, $vars[$name]) }
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
# The label of the installed copy's button, "Update" in Russian (the portable copy's button opens a browser).
$updateLabel = -join [char[]](0x41E, 0x431, 0x43D, 0x43E, 0x432, 0x438, 0x442, 0x44C)

function Check($ok, $label) { if (!$ok) { throw "FAILED: $label" }; Write-Output "OK  $label" }
function Feed($tag, $asset) {
    $assets = @()
    if ($asset) { $assets += @{ name = 'Folio.exe'; browser_download_url = ([Uri]$asset).AbsoluteUri } }
    $json = @{ tag_name = $tag; html_url = "https://github.com/Raiscom/Folio/releases/tag/$tag"; assets = $assets } | ConvertTo-Json -Depth 4
    [IO.File]::WriteAllText("$dir\latest.json", $json)
    $env:FOLIO_UPDATE_URL = ([Uri]"$dir\latest.json").AbsoluteUri
    # Forget the last check so the next start asks again.
    Remove-Item "$dir\settings.ini" -ErrorAction SilentlyContinue
}
function WaitFor($condition, $seconds = 20) {
    $deadline = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $deadline) { if (& $condition) { return $true }; Start-Sleep -Milliseconds 200 }
    return $false
}
function Title($process) { $process.Refresh(); return $process.MainWindowTitle }
function Element($process, $automationId) {
    $process.Refresh()
    if ($process.HasExited -or $process.MainWindowHandle -eq [IntPtr]::Zero) { return $null }
    $window = [Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
    $condition = New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::AutomationIdProperty, $automationId)
    return $window.FindFirst([Windows.Automation.TreeScope]::Descendants, $condition)
}
function Offered($process) { $b = Element $process 'UpdateAction'; return $b -and $b.Current.IsEnabled -and !$b.Current.IsOffscreen -and $b.Current.Name -eq $updateLabel }
function Press($process, $automationId) { (Element $process $automationId).GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke() }
function Installed() { Get-Process Folio -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe } }
function Close($process) { $process.CloseMainWindow() | Out-Null; if (!$process.WaitForExit(10000)) { $process.Kill() } }

$exe = "$dir\Programs\Folio\Folio.exe"
$started = Get-Date
try {
    Feed 'v1.0' $null
    $setup = Start-Process "$root\Folio-Setup.exe" -ArgumentList '/S', '/desktop' -Wait -PassThru
    Check ($setup.ExitCode -eq 0) 'silent install'
    Check (Test-Path $exe) 'Folio.exe in the per-user Programs folder'
    Check ((Get-AuthenticodeSignature $exe).SignerCertificate.Thumbprint -eq $thumbprint) 'installed Folio.exe carries the Folio signature'
    $entry = Get-ItemProperty "$reg\Software\Microsoft\Windows\CurrentVersion\Uninstall\Folio"
    Check ($entry.DisplayName -eq 'Folio' -and $entry.UninstallString -eq "`"$exe`" --uninstall" -and $entry.Publisher -eq 'Talulah (Raiscom)') 'entry in Installed apps'
    Check ((Get-ItemProperty "$reg\Software\Classes\.md").'(default)' -eq 'Folio.Markdown') '.md files open with Folio'
    Check ((Get-ItemProperty "$reg\Software\Classes\Folio.Markdown\shell\open\command").'(default)' -eq "`"$exe`" `"%1`"") 'open command passes the file'
    Check ((Get-ItemProperty "$reg\Software\RegisteredApplications").Folio) 'Folio listed in Default apps'
    $shell = New-Object -ComObject WScript.Shell
    Check ($shell.CreateShortcut("$dir\Start Menu\Folio.lnk").TargetPath -eq $exe) 'Start menu shortcut'
    Check ($shell.CreateShortcut("$dir\Desktop\Folio.lnk").TargetPath -eq $exe) 'desktop shortcut'

    $docs = (New-Item -Type Directory "$dir\docs").FullName
    Set-Content "$docs\One.md" '# One' -Encoding UTF8
    Set-Content "$docs\Two.md" '# Two' -Encoding UTF8
    $first = Start-Process $exe -ArgumentList "`"$docs\One.md`"" -PassThru
    Check (WaitFor { (Title $first) -like '*One.md*' }) 'installed Folio opens a document'
    $second = Start-Process $exe -ArgumentList "`"$docs\Two.md`"" -PassThru
    Check ($second.WaitForExit(10000)) 'second launch exits'
    Check (WaitFor { (Title $first) -like '*Two.md*' }) 'its file opens in the window already open'
    Close $first

    # A damaged download is refused and the running copy stays.
    $bytes = [IO.File]::ReadAllBytes("$root\Folio.exe"); $bytes[5000] = $bytes[5000] -bxor 1
    [IO.File]::WriteAllBytes("$dir\damaged.exe", $bytes)
    Feed 'v99.0' "$dir\damaged.exe"
    $env:FOLIO_VERSION = '1.0'
    $app = Start-Process $exe -ArgumentList "`"$docs\One.md`"" -PassThru
    Check (WaitFor { Offered $app }) 'installed copy offers to install the update'
    Press $app 'UpdateAction'
    # Refused: the bar names the signature problem and the action button is hidden.
    Check (WaitFor { $t = Element $app 'UpdateText'; $b = Element $app 'UpdateAction'; $t -and $t.Current.Name -like '*Folio*' -and (!$b -or $b.Current.IsOffscreen) }) 'damaged update refused'
    Check (!$app.HasExited -and !(Test-Path "$dir\Programs\Folio\Folio.new")) 'refused file removed, Folio keeps running'
    Close $app

    # The genuine signed build replaces the running copy and reopens the document.
    Feed 'v99.0' "$root\Folio.exe"
    $app = Start-Process $exe -ArgumentList "`"$docs\One.md`"" -PassThru
    Check (WaitFor { Offered $app }) 'signed update offered'
    Press $app 'UpdateAction'
    Check ($app.WaitForExit(20000)) 'old version closes itself'
    $script:next = $null
    Check (WaitFor { $script:next = Installed | Select-Object -First 1; $script:next -and (Title $script:next) -like '*One.md*' }) 'new version starts with the same document'
    Check (WaitFor { !(Test-Path "$dir\Programs\Folio\Folio.old") }) 'old copy cleaned up'
    Close $script:next
    Check (WaitFor { !(Installed) }) 'all installed windows closed'

    $uninstall = Start-Process $exe -ArgumentList '--uninstall', '/S' -Wait -PassThru
    Check ($uninstall.ExitCode -eq 0) 'silent uninstall'
    Check (!(Test-Path "$reg\Software\Microsoft\Windows\CurrentVersion\Uninstall\Folio")) 'entry removed from Installed apps'
    Check (!(Test-Path "$reg\Software\Classes\Folio.Markdown") -and !(Get-ItemProperty "$reg\Software\Classes\.md").'(default)') '.md association removed'
    Check (!(Test-Path "$dir\Start Menu\Folio.lnk") -and !(Test-Path "$dir\Desktop\Folio.lnk")) 'shortcuts removed'
    Check (!(Test-Path "$dir\Programs\Folio")) 'program folder removed'
    Write-Output 'ALL INSTALL CHECKS PASSED'
} finally {
    Get-Process Folio -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$dir\*" } | Stop-Process -Force
    foreach ($name in $saved.Keys) { [Environment]::SetEnvironmentVariable($name, $saved[$name]) }
    Remove-Item $reg -Recurse -Force -ErrorAction SilentlyContinue
    Start-Sleep -Milliseconds 500
    Remove-Item $dir -Recurse -Force -ErrorAction SilentlyContinue
    # The uninstalled Folio.exe parks itself in the temporary folder.
    Get-ChildItem $env:TEMP -Filter 'Folio-removed-*.exe' | Where-Object CreationTime -ge $started | Remove-Item -ErrorAction SilentlyContinue
}
