param([Parameter(Mandatory=$true)][ValidateSet('Install','Remove')][string]$Action)
$ErrorActionPreference = 'Stop'
$packageName = 'ProtagonistLabs.FileLabs'
$installRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$logRoot = Join-Path $env:LOCALAPPDATA 'FileLabs'
$logPath = Join-Path $logRoot 'ExplorerRegistration.log'
New-Item -ItemType Directory -Path $logRoot -Force | Out-Null

if ($Action -eq 'Remove') {
    Get-AppxPackage -Name $packageName -ErrorAction SilentlyContinue | Remove-AppxPackage -ErrorAction SilentlyContinue
    $certificatePath = Join-Path $installRoot 'FileLabs-PackageSigning.cer'
    if (Test-Path $certificatePath) {
        $certificate = [System.Security.Cryptography.X509Certificates.X509Certificate2]::new($certificatePath)
        foreach ($storeName in @('TrustedPeople', 'Root')) {
            $store = [System.Security.Cryptography.X509Certificates.X509Store]::new($storeName, 'LocalMachine')
            try {
                $store.Open([System.Security.Cryptography.X509Certificates.OpenFlags]::ReadWrite)
                $matches = $store.Certificates.Find([System.Security.Cryptography.X509Certificates.X509FindType]::FindByThumbprint, $certificate.Thumbprint, $false)
                foreach ($match in $matches) { $store.Remove($match) }
            } finally { $store.Close() }
        }
    }
    "Removed File Labs Explorer package registration: $(Get-Date -Format o)" | Out-File $logPath -Encoding utf8
    exit 0
}

try {
    $package = Join-Path $installRoot 'FileLabs-Sparse.msix'
    if (-not (Test-Path $package)) { throw "Signed sparse package is missing: $package" }
    Add-AppxPackage -Path $package -ExternalLocation $installRoot -ForceUpdateFromAnyVersion -ErrorAction Stop
    "Successfully registered File Labs Explorer package: $(Get-Date -Format o)" | Out-File $logPath -Encoding utf8
}
catch {
    ($_ | Format-List * -Force | Out-String) | Out-File $logPath -Append -Encoding utf8
    if ($_.Exception) { $_.Exception.ToString() | Out-File $logPath -Append -Encoding utf8 }
    exit 1
}
