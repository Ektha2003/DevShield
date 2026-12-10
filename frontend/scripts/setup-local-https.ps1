$ErrorActionPreference = 'Stop'

$httpsDirectory = Join-Path $env:LOCALAPPDATA 'DevShield\https'
$certificatePath = Join-Path $httpsDirectory 'localhost.pem'
$privateKeyPath = Join-Path $httpsDirectory 'localhost.key'

New-Item -ItemType Directory -Force -Path $httpsDirectory | Out-Null
dotnet dev-certs https --trust
if ($LASTEXITCODE -ne 0) {
    throw 'Could not create or trust the ASP.NET Core localhost development certificate.'
}

dotnet dev-certs https --export-path $certificatePath --format Pem --no-password
if ($LASTEXITCODE -ne 0 -or -not (Test-Path $certificatePath) -or -not (Test-Path $privateKeyPath)) {
    throw 'Could not export the localhost certificate and key for Vite.'
}

$account = "$env:USERDOMAIN\$env:USERNAME"
icacls $httpsDirectory /inheritance:r /grant:r "${account}:(OI)(CI)F" | Out-Null
if ($LASTEXITCODE -ne 0) {
    throw 'Could not restrict the exported development certificate directory to the current Windows user.'
}

Write-Output "Trusted localhost certificate exported to $httpsDirectory"
Write-Output 'Vite will use https://localhost:5173 and proxy API requests to https://localhost:7235.'
