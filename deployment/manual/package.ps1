# Run after reviewing and testing the exact git revision from the repository root.
param(
    [Parameter(Mandatory)][string]$OutputDirectory,
    [Parameter(Mandatory)][ipaddress]$PublicAddress
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
$package = Join-Path $OutputDirectory 'package'
$revision = git rev-parse --short=12 HEAD
if (Test-Path $package) {throw 'Choose a fresh output directory.'}
New-Item -ItemType Directory -Path $package, "$package/analyzer" | Out-Null
git archive -o "$OutputDirectory/source.tar" HEAD backend frontend tools deployment/manual
tar -xf "$OutputDirectory/source.tar" -C $OutputDirectory
Push-Location $OutputDirectory
try {
    dotnet publish backend/DevShield.API -c Release -r linux-x64 --self-contained false -p:UseAppHost=false -p:DebugType=None -o "$package/api"
    npm --prefix frontend ci
    npm --prefix frontend run build
    Copy-Item frontend/dist "$package/site" -Recurse
    & ./deployment/manual/assemble.ps1 -Package $package -Revision $revision -PublicAddress $PublicAddress
} finally { Pop-Location }
