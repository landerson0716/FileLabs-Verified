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
Add-AppxPackage -Register $manifest -ExternalLocation $installRoot -ForceUpdateFromAnyVersion
