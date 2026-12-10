param([Parameter(Mandatory=$true)][ValidateSet('Install','Remove')][string]$Action)
$ErrorActionPreference='Stop'
$packageName='ProtagonistLabs.FileLabs'
if($Action -eq 'Remove'){
  Get-AppxPackage -Name $packageName -ErrorAction SilentlyContinue | Remove-AppxPackage -ErrorAction SilentlyContinue
  exit 0
}
$installRoot=Split-Path -Parent $MyInvocation.MyCommand.Path
$manifest=Join-Path $installRoot 'AppxManifest.xml'
if(!(Test-Path $manifest) -or !(Test-Path (Join-Path $installRoot 'ExplorerCommand.dll')) -or !(Test-Path (Join-Path $installRoot 'FileLabs.exe'))){
  throw 'File Labs modern Explorer extension files are incomplete.'
}
# A registration left by an older install, or by another folder, keeps Explorer on the old menu: clear it first.
Get-AppxPackage -Name $packageName -ErrorAction SilentlyContinue | Remove-AppxPackage -ErrorAction SilentlyContinue
# The installer runs this hidden: an old note from an earlier failure would be read as this one, so clear it first.
$log = Join-Path $env:TEMP 'FileLabs-explorer-register.txt'
Remove-Item -LiteralPath $log -ErrorAction SilentlyContinue
try {
  Add-AppxPackage -Register $manifest -ExternalLocation $installRoot -ForceUpdateFromAnyVersion
} catch {
  # Keep the reason where it can be read, with the Developer Mode setting it saw, then fail the step.
  $devMode = 'not set'
  try {
    $devMode = (Get-ItemProperty -LiteralPath 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\AppModelUnlock' `
      -Name AllowDevelopmentWithoutDevLicense -ErrorAction Stop).AllowDevelopmentWithoutDevLicense
  } catch { }
  $hint = ''
  if (($_ | Out-String) -match '0x80073CFF|sideloading') {
    $hint = "`r`n`r`n0x80073CFF: Windows refuses an app package that is not signed unless Developer Mode is on." +
      "`r`nSettings > System > For developers > Developer Mode. Setup turns it on before it registers."
  }
  ("File Labs modern Explorer commands were not registered at " + (Get-Date).ToString('u') +
    "`r`nDeveloper Mode (AllowDevelopmentWithoutDevLicense): " + $devMode +
    "`r`n`r`n" + ($_ | Out-String) + $hint) |
    Set-Content -LiteralPath $log -Encoding UTF8
  throw
}
