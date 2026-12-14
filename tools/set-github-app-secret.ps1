# Local development only. Pass JSON through stdin to keep the value out of process arguments.
$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot '../backend/DevShield.API/DevShield.API.csproj'
$secret = Read-Host 'Paste the GitHub App client secret (input hidden)' -AsSecureString
try {
    $value = [System.Net.NetworkCredential]::new('', $secret).Password
    if ([string]::IsNullOrWhiteSpace($value) -or $value -match '[\s*]' -or $value -match '^(Iv23|Ov23|gh[pours]_|github_pat_|-----)') {
        throw 'Enter the full client secret from the GitHub App credentials page.'
    }
    @{ 'GitHub:AppClientSecret' = $value } | ConvertTo-Json -Compress |
        dotnet user-secrets set --project $project | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Could not save the GitHub App client secret.' }
    Write-Output 'Saved GitHub:AppClientSecret for development. Restart DevShield.API and start linking again.'
} finally {
    $value = $null
    $secret.Dispose()
}
