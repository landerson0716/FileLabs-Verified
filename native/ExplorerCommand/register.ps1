param([Parameter(Mandatory=$true)][ValidateSet('Install','Remove')][string]$Action)
$ErrorActionPreference='Stop'
$packageName='ProtagonistLabs.FileLabs'
# The note the user sends when the first menu stays empty. It is cleared at the start of every run, so an old
# failure is never read as this one.
$log = Join-Path $env:TEMP 'FileLabs-explorer-register.txt'
Remove-Item -LiteralPath $log -ErrorAction SilentlyContinue
# Registered copies of the manifest, which must sit in a folder the signed-in user can write: see below.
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

# Windows writes a folder called microsoft.system.package.metadata beside the manifest it registers. Under
# Program Files the signed-in user cannot write, so Windows answered "Access is denied" (0x80070005) and the
# first menu stayed empty. Register a copy of the manifest from the user's own folder instead; the program
# files stay where Setup put them and are named as the package's outside folder.
$packageDirManifest = Join-Path $packageDir 'AppxManifest.xml'
Remove-Item -LiteralPath $packageDir -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Path $packageDir -Force | Out-Null
Copy-Item -LiteralPath $manifest -Destination $packageDirManifest -Force
Get-ChildItem -LiteralPath $installRoot -Filter '*.png' -File | Copy-Item -Destination $packageDir -Force

try {
  Add-AppxPackage -Register $packageDirManifest -ExternalLocation $installRoot -ForceUpdateFromAnyVersion
  Note ("File Labs modern Explorer commands were registered at " + (Get-Date).ToString('u') +
    "`r`nManifest: " + $packageDirManifest +
    "`r`nFolder of the program files: " + $installRoot)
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
      "`r`nIf this note names a folder under Program Files, Setup is older than 1.0.87."
  }
  Note ("File Labs modern Explorer commands were not registered at " + (Get-Date).ToString('u') +
    "`r`nDeveloper Mode (AllowDevelopmentWithoutDevLicense): " + $devMode +
    "`r`nManifest: " + $packageDirManifest +
    "`r`nFolder of the program files: " + $installRoot +
    "`r`n`r`n" + $detail + $hint)
  throw
}
