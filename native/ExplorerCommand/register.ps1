param([Parameter(Mandatory=$true)][ValidateSet('Install','Remove')][string]$Action)
$ErrorActionPreference = 'Stop'
$packageName = 'ProtagonistLabs.FileLabs'
$installRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
if ($Action -eq 'Remove') {
    Get-AppxPackage -Name $packageName -ErrorAction SilentlyContinue | Remove-AppxPackage -ErrorAction SilentlyContinue
    $certificatePath = Join-Path $installRoot 'FileLabs-PackageSigning.cer'
    if (Test-Path $certificatePath) {
        $certificate = [System.Security.Cryptography.X509Certificates.X509Certificate2]::new($certificatePath)
        $store = [System.Security.Cryptography.X509Certificates.X509Store]::new('TrustedPeople', 'LocalMachine')
        try {
            $store.Open([System.Security.Cryptography.X509Certificates.OpenFlags]::ReadWrite)
            $matches = $store.Certificates.Find([System.Security.Cryptography.X509Certificates.X509FindType]::FindByThumbprint, $certificate.Thumbprint, $false)
            foreach ($match in $matches) { $store.Remove($match) }
        } finally { $store.Close() }
    }
    exit 0
}
$package = Join-Path $installRoot 'FileLabs-Sparse.msix'
if (-not (Test-Path $package)) { throw "Signed sparse package is missing: $package" }
Add-AppxPackage -Path $package -ExternalLocation $installRoot -ForceUpdateFromAnyVersion
