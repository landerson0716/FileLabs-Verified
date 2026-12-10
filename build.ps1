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

[xml]$csproj = Get-Content $project
$version = $csproj.Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
if (-not $version) { throw "No <Version> in $project" }
Write-Host "File Labs $version" -ForegroundColor Cyan

# Self-contained: the installer must not depend on a .NET runtime being present.
if (Test-Path $publishDir) { Remove-Item $publishDir -Recurse -Force }
dotnet publish $project -c Release -r win-x64 --self-contained true -o $publishDir --nologo -v quiet
if ($LASTEXITCODE -ne 0) { throw "publish failed" }

$size = (Get-ChildItem $publishDir -Recurse -File | Measure-Object -Property Length -Sum).Sum / 1MB
Write-Host ("  published: {0:N0} MB in dist\app" -f $size) -ForegroundColor DarkGray

# The Windows 11 first-menu commands (native\ExplorerCommand) as the GitHub workflow builds them: the same MSVC
# command line, into the published folder, so the installer carries them and a local build is complete.
$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
$vs = if (Test-Path $vswhere) { & $vswhere -latest -products '*' -property installationPath } else { $null }
if (-not $vs) { throw "Visual Studio C++ build tools not found - install 'Desktop development with C++' so the Windows 11 Explorer commands can be built" }
$vcvars = Join-Path $vs 'VC\Auxiliary\Build\vcvars64.bat'
if (-not (Test-Path $vcvars)) { throw "vcvars64.bat not found under $vs - install the C++ build tools" }
$nativeSrc = (Resolve-Path (Join-Path $root 'native\ExplorerCommand\ExplorerCommand.cpp')).Path
$nativeDef = (Resolve-Path (Join-Path $root 'native\ExplorerCommand\ExplorerCommand.def')).Path
$nativeOut = Join-Path $publishDir 'ExplorerCommand.dll'
# Through a small batch file: vcvars64.bat sets the compiler's paths for that session, and the quoting stays in one place.
# Written with CRLF line ends, which cmd's batch parser expects, whatever this script's own line ends are.
$nativeBat = Join-Path ([System.IO.Path]::GetTempPath()) "filelabs-native-$(Get-Random).bat"
$nativeBatText = @(
    '@echo off'
    'call "' + $vcvars + '" >nul'
    'cl /nologo /LD /EHsc /std:c++17 /DUNICODE /D_UNICODE "' + $nativeSrc + '" "' + $nativeDef + '" shell32.lib /link /OUT:"' + $nativeOut + '"'
) -join "`r`n"
[System.IO.File]::WriteAllText($nativeBat, $nativeBatText + "`r`n", [System.Text.Encoding]::ASCII)
& cmd /c $nativeBat
$nativeCode = $LASTEXITCODE
Remove-Item -LiteralPath $nativeBat -Force -ErrorAction SilentlyContinue
if ($nativeCode -ne 0 -or -not (Test-Path $nativeOut)) { throw 'Native Explorer extension compilation failed.' }
Copy-Item (Join-Path $root 'native\ExplorerCommand\AppxManifest.xml') $publishDir
Copy-Item (Join-Path $root 'native\ExplorerCommand\*.png') $publishDir
Copy-Item (Join-Path $root 'native\ExplorerCommand\register.ps1') (Join-Path $publishDir 'Register-ExplorerExtension.ps1')
Write-Host '  ExplorerCommand.dll built for the Windows 11 menu' -ForegroundColor DarkGray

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
