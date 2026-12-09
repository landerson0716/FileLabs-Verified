param([Parameter(Mandatory=$true)][ValidateSet('Install','Remove')][string]$Action)
$ErrorActionPreference = 'Stop'
$packageName = 'ProtagonistLabs.FileLabs'
$installRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
if ($Action -eq 'Remove') {
    Get-AppxPackage -Name $packageName -ErrorAction SilentlyContinue | Remove-AppxPackage -ErrorAction SilentlyContinue
    exit 0
}
$package = Join-Path $installRoot 'FileLabs-Sparse.msix'
if (-not (Test-Path $package)) { throw "Signed sparse package is missing: $package" }
Add-AppxPackage -Path $package -ExternalLocation $installRoot -ForceUpdateFromAnyVersion
