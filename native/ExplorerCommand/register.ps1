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
try {
  Add-AppxPackage -Register $manifest -ExternalLocation $installRoot -ForceUpdateFromAnyVersion
} catch {
  # The installer runs this hidden: keep the reason where it can be read, then fail the step.
  $log = Join-Path $env:TEMP 'FileLabs-explorer-register.txt'
  ("File Labs modern Explorer commands were not registered at " + (Get-Date).ToString('u') + "`r`n`r`n" + ($_ | Out-String)) |
    Set-Content -LiteralPath $log -Encoding UTF8
  throw
}
