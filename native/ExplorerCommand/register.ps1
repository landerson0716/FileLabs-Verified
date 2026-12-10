param([Parameter(Mandatory=$true)][ValidateSet('Install','Remove')][string]$Action)
$ErrorActionPreference='Stop'
$packageName='ProtagonistLabs.FileLabs'
# The note the user sends when the first menu stays empty. It is cleared at the start of every run, so an old
# failure is never read as this one.
$log = Join-Path $env:TEMP 'FileLabs-explorer-register.txt'
Remove-Item -LiteralPath $log -ErrorAction SilentlyContinue
# 1.0.87 copied the manifest here. Registration also has to write in the program folder, so the copy did not
# help; the note stays only to clean it up.
$packageDir = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'ProtagonistLabs\FileLabs\ExplorerPackage'
function Note([string]$text) { Set-Content -LiteralPath $log -Value $text -Encoding UTF8 }

if($Action -eq 'Remove'){
  Get-AppxPackage -Name $packageName -ErrorAction SilentlyContinue | Remove-AppxPackage -ErrorAction SilentlyContinue
  Remove-Item -LiteralPath $packageDir -Recurse -Force -ErrorAction SilentlyContinue
  exit 0
}

$installRoot=Split-Path -Parent $MyInvocation.MyCommand.Path
$manifest=Join-Path $installRoot 'AppxManifest.xml'
if(!(Test-Path $manifest) -or !(Test-Path (Join-Path $installRoot 'ExplorerCommand.dll')) -or !(Test-Path (Join-Path $installRoot 'FileLabs.exe'))){
  throw 'File Labs modern Explorer extension files are incomplete.'
}
# A registration left by an older install, or by another folder, keeps Explorer on the old menu: clear it first.
Get-AppxPackage -Name $packageName -ErrorAction SilentlyContinue | Remove-AppxPackage -ErrorAction SilentlyContinue
Remove-Item -LiteralPath $packageDir -Recurse -Force -ErrorAction SilentlyContinue

$elevated = 'unknown'
try {
  $elevated = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole(
    [Security.Principal.WindowsBuiltInRole]::Administrator)
} catch { }

# Register in place. Windows writes a folder called microsoft.system.package.metadata beside the manifest and
# adjusts the permissions of the program folder, so this needs administrator rights: the 1.0.86 report showed
# "Access is denied" (0x80070005) when Setup ran this step as the signed-in user.
try {
  Add-AppxPackage -Register $manifest -ExternalLocation $installRoot -ForceUpdateFromAnyVersion
  $package = Get-AppxPackage -Name $packageName -ErrorAction SilentlyContinue
  if (!$package) { throw 'Windows reported no error, but the File Labs package is not registered.' }
  Note ("File Labs modern Explorer commands were registered at " + (Get-Date).ToString('u') +
    "`r`nPackage: " + $package.PackageFullName +
    "`r`nStatus: " + $package.Status +
    "`r`nManifest: " + $manifest +
    "`r`nFolder of the program files: " + $installRoot +
    "`r`nAdministrator: " + $elevated)
} catch {
  # Keep the reason where it can be read, with the Developer Mode setting it saw, then fail the step.
  $devMode = 'not set'
  try {
    $devMode = (Get-ItemProperty -LiteralPath 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\AppModelUnlock' `
      -Name AllowDevelopmentWithoutDevLicense -ErrorAction Stop).AllowDevelopmentWithoutDevLicense
  } catch { }
  $detail = $_ | Out-String
  $hint = ''
  if ($detail -match '0x80073CFF|sideloading') {
    $hint = "`r`n`r`n0x80073CFF: Windows refuses an app package that is not signed unless Developer Mode is on." +
      "`r`nSettings > System > For developers > Developer Mode. Setup turns it on before it registers."
  } elseif ($detail -match '0x80070005') {
    $hint = "`r`n`r`n0x80070005: Windows was not allowed to write beside the manifest." +
      "`r`nSetup must run this step as administrator; the line below says whether it did."
  }
  Note ("File Labs modern Explorer commands were not registered at " + (Get-Date).ToString('u') +
    "`r`nDeveloper Mode (AllowDevelopmentWithoutDevLicense): " + $devMode +
    "`r`nAdministrator: " + $elevated +
    "`r`nManifest: " + $manifest +
    "`r`nFolder of the program files: " + $installRoot +
    "`r`n`r`n" + $detail + $hint)
  throw
}
