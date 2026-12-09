<#
    Publishes File Labs and wraps it in an installer.

    Output: dist\FileLabs-<version>-setup.exe

    The version comes from the csproj alone, so a release is bumped in exactly one place.
#>
[CmdletBinding()]
param(
    [switch]$SkipInstaller
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$project = Join-Path $root 'FileExplorer.csproj'
$publishDir = Join-Path $root 'dist\app'
$nativeDir = Join-Path $root 'native\ExplorerCommand'

[xml]$csproj = Get-Content $project
$version = $csproj.Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
if (-not $version) { throw "No <Version> in $project" }
Write-Host "File Labs $version" -ForegroundColor Cyan

# Self-contained: the installer must not depend on a .NET runtime being present.
if (Test-Path $publishDir) { Remove-Item $publishDir -Recurse -Force }
dotnet publish $project -c Release -r win-x64 --self-contained true -o $publishDir --nologo -v quiet
if ($LASTEXITCODE -ne 0) { throw "publish failed" }

# Build and package the Windows 11 Explorer command extension beside FileLabs.exe.
# Its COM server resolves FileLabs.exe relative to ExplorerCommand.dll, and the
# external-location manifest and registration script must live in this same folder.
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
if (-not (Test-Path $vswhere)) { throw "Visual Studio Installer / C++ Build Tools (MSVC x64) is required to build the Explorer context-menu extension." }
$vs = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (-not $vs) { throw "MSVC x64 build tools were not found. Install the Visual Studio C++ build tools to package the Explorer extension." }
$vcvars = Join-Path $vs 'VC\Auxiliary\Build\vcvars64.bat'
if (-not (Test-Path $vcvars)) { throw "MSVC environment script not found: $vcvars" }

$cpp = Join-Path $nativeDir 'ExplorerCommand.cpp'
$def = Join-Path $nativeDir 'ExplorerCommand.def'
$dll = Join-Path $publishDir 'ExplorerCommand.dll'
$compile = 'call "{0}" >nul && cl.exe /nologo /LD /EHsc /std:c++17 /DUNICODE /D_UNICODE "{1}" /link /DEF:"{2}" /OUT:"{3}"' -f $vcvars, $cpp, $def, $dll
& $env:ComSpec /d /s /c $compile
if ($LASTEXITCODE -ne 0 -or -not (Test-Path $dll)) { throw "ExplorerCommand.dll build failed." }

Copy-Item (Join-Path $nativeDir 'AppxManifest.xml') (Join-Path $publishDir 'AppxManifest.xml') -Force
Copy-Item (Join-Path $nativeDir 'register.ps1') (Join-Path $publishDir 'Register-ExplorerExtension.ps1') -Force
Copy-Item (Join-Path $root 'app.ico') (Join-Path $publishDir 'app.ico') -Force
Add-Type -AssemblyName System.Drawing
$icon = [System.Drawing.Icon]::new((Join-Path $root 'app.ico'))
try { $bitmap = $icon.ToBitmap(); try { $bitmap.Save((Join-Path $publishDir 'app.png'), [System.Drawing.Imaging.ImageFormat]::Png) } finally { $bitmap.Dispose() } }
finally { $icon.Dispose() }
$manifestText = Get-Content (Join-Path $publishDir 'AppxManifest.xml') -Raw
$manifestText = [regex]::Replace($manifestText, '(?<=<Identity Name="ProtagonistLabs.FileLabs" Publisher="CN=Protagonist Labs" Version=")[^"]+', "$version.0", 1)
Set-Content -Path (Join-Path $publishDir 'AppxManifest.xml') -Value $manifestText -Encoding UTF8

# Build a sparse MSIX to give the unpackaged desktop app package identity for
# Windows 11's modern IExplorerCommand context-menu extension.
$kitRoot = Join-Path \${env:ProgramFiles(x86)} 'Windows Kits\10\bin'
$makeappx = Get-ChildItem $kitRoot -Filter MakeAppx.exe -Recurse | Sort-Object FullName -Descending | Select-Object -First 1
$signtool = Get-ChildItem $kitRoot -Filter SignTool.exe -Recurse | Sort-Object FullName -Descending | Select-Object -First 1
if (-not $makeappx -or -not $signtool) { throw "Windows SDK MakeAppx.exe and SignTool.exe are required." }
$packageRoot = Join-Path $root 'dist\sparse-package'
New-Item -ItemType Directory -Path $packageRoot -Force | Out-Null
Copy-Item (Join-Path $publishDir 'AppxManifest.xml') $packageRoot -Force
Copy-Item (Join-Path $publishDir 'app.png') $packageRoot -Force
$msix = Join-Path $root 'dist\FileLabs-Sparse.msix'
& $makeappx.FullName pack /d $packageRoot /p $msix /nv
if ($LASTEXITCODE -ne 0) { throw "MakeAppx failed." }
$cert = New-SelfSignedCertificate -Type Custom -Subject 'CN=Protagonist Labs' -KeyUsage DigitalSignature -CertStoreLocation 'Cert:\CurrentUser\My' -TextExtension @('2.5.29.37={text}1.3.6.1.5.5.7.3.3') -NotAfter (Get-Date).AddYears(5)
$passwordText = [Guid]::NewGuid().ToString('N')
$password = ConvertTo-SecureString -String $passwordText -AsPlainText -Force
$pfx = Join-Path $env:TEMP 'FileLabs-PackageSigning.pfx'
Export-PfxCertificate -Cert $cert -FilePath $pfx -Password $password | Out-Null
$cerPath = Join-Path $publishDir 'FileLabs-PackageSigning.cer'
Export-Certificate -Cert $cert -FilePath $cerPath | Out-Null
Import-Certificate -FilePath $cerPath -CertStoreLocation 'Cert:\CurrentUser\TrustedPeople' | Out-Null
& $signtool.FullName sign /fd SHA256 /f $pfx /p $passwordText $msix
if ($LASTEXITCODE -ne 0) { throw "SignTool failed." }
& $signtool.FullName verify /pa /v $msix
if ($LASTEXITCODE -ne 0) { throw "Signed sparse package verification failed." }
Copy-Item $msix (Join-Path $publishDir 'FileLabs-Sparse.msix') -Force
Remove-Item $pfx -Force



$size = (Get-ChildItem $publishDir -Recurse -File | Measure-Object -Property Length -Sum).Sum / 1MB
Write-Host ("  published: {0:N0} MB in dist\app" -f $size) -ForegroundColor DarkGray

if ($SkipInstaller) { return }

$iscc = @(
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw "ISCC.exe not found - install Inno Setup 6" }

& $iscc "/DAppVersion=$version" (Join-Path $root 'installer\FileLabs.iss') /Q
if ($LASTEXITCODE -ne 0) { throw "installer failed" }

$setup = Join-Path $root "dist\FileLabs-$version-setup.exe"
Write-Host ("  installer: {0} ({1:N1} MB)" -f $setup, ((Get-Item $setup).Length / 1MB)) -ForegroundColor Green
