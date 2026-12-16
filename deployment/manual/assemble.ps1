param(
    [Parameter(Mandatory)][string]$Package,
    [Parameter(Mandatory)][ValidatePattern('^[0-9a-f]{12}$')][string]$Revision,
    [Parameter(Mandatory)][ipaddress]$PublicAddress
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$Package = [IO.Path]::GetFullPath($Package)
$api = Join-Path $Package 'api'
if ((Get-Content "$api/DevShield.API.deps.json" -Raw | ConvertFrom-Json -AsHashtable).runtimeTarget.name -ne '.NETCoreApp,Version=v10.0/linux-x64') {throw 'Unexpected runtime'}
if (!(Test-Path "$Package/site/index.html")) {throw 'Missing site'}
if (Test-Path "$api/appsettings.Development.json") {Remove-Item -LiteralPath "$api/appsettings.Development.json"}
if ((Get-Content "$api/appsettings.json" -Raw | ConvertFrom-Json).PSObject.Properties.Name | Where-Object {$_ -notin 'AllowedHosts','Logging'}) {throw 'Review appsettings before release'}
New-Item -ItemType Directory -Path "$Package/analyzer" -Force | Out-Null
Copy-Item tools/typescript-analyzer/package*.json,tools/typescript-analyzer/index.mjs "$Package/analyzer"
foreach ($file in 'Dockerfile','.dockerignore','compose.yaml','https.yaml','role.py','grants.sql','http.conf','https.conf','install.sh','verify.sh','https-site.sh') {
    [IO.File]::WriteAllText("$Package/$file", [IO.File]::ReadAllText("$PSScriptRoot/$file").Replace([string][char]13,''))
}
function Write-ReleaseLines($name, $items) {
    [IO.File]::WriteAllLines("$Package/$name",[string[]]$items)
    [IO.File]::WriteAllText("$Package/$name",[IO.File]::ReadAllText("$Package/$name").Replace([string][char]13,''))
}
$migrations = 'backend/DevShield.Infrastructure/Persistence/Migrations'
$history = Get-ChildItem "$migrations/20*.cs" | Where-Object Name -NotLike '*.Designer.cs' | ForEach-Object BaseName
$tables = Select-String -Path "$migrations/ApplicationDbContextModelSnapshot.cs" -Pattern 'b\.ToTable\("([a-z_]+)"' | ForEach-Object {$_.Matches[0].Groups[1].Value}
if (!$tables -or !$history) {throw 'Missing schema manifest'}
[array]::Sort($tables, [StringComparer]::Ordinal)
Write-ReleaseLines 'tables.txt' $tables
Write-ReleaseLines 'migrations.txt' ($history | Sort-Object)
Write-ReleaseLines 'public-host' $PublicAddress.IPAddressToString
Write-ReleaseLines 'revision' $Revision
if (Get-ChildItem $Package -Recurse -Force | Where-Object { $_.Name -match '^\.env|\.pem$|\.pfx$|\.key$|\.map$|secrets\.json|appsettings\..+\.json' -or $_.LinkType }) {throw 'Unexpected files'}
if (Get-ChildItem "$Package/site" -Recurse -File -Include '*.js','*.html' | Select-String 'localhost:\d+|devtunnels\.ms') {throw 'Unexpected development URL'}
$tarball = Join-Path (Split-Path $Package) "devshield-$Revision.tar.gz"
tar -czf $tarball -C $Package .
Get-FileHash $tarball | Format-List Path,Hash
