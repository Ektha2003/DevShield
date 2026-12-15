# Windows rehearsal only. Creates a fresh disposable loopback cluster and never uses User Secrets.
param([Parameter(Mandatory)][string]$Package, [string]$Bin='C:\Program Files\PostgreSQL\18\bin')
$ErrorActionPreference='Stop'
$PSNativeCommandUseErrorActionPreference=$true
$Package=(Resolve-Path $Package).Path
$test=New-Item -ItemType Directory -Path (Join-Path $env:TEMP "devshield-rehearsal-$([guid]::NewGuid())")
$pg="$test/db"
$pwfile="$test/initial"
$rolefile="$test/runtime"
$env:PGPASSWORD=[Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
$role=[Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(32)).ToLowerInvariant()
$env:PGPASSWORD | Set-Content -LiteralPath $pwfile -Encoding ascii
"RUNTIME_PASSWORD=$role" | Set-Content -LiteralPath $rolefile -Encoding ascii
try {
    & "$Bin/initdb.exe" -D $pg -U devshield --auth=scram-sha-256 "--pwfile=$pwfile" -E UTF8 --locale=C *> "$test/init.log"
    & "$Bin/pg_ctl.exe" -D $pg -l "$test/postgres.log" -o "-h 127.0.0.1 -p 55935" -w start
    try {
        $env:PGHOST='127.0.0.1'
        $env:PGPORT='55935'
        $env:PGUSER='devshield'
        $env:PGDATABASE='devshield'
        & "$Bin/createdb.exe" --maintenance-db=postgres devshield
        $env:ASPNETCORE_ENVIRONMENT=$env:DOTNET_ENVIRONMENT='Production'
        $env:Database__ApplyMigrationsOnStartup='false'
        $env:Hangfire__Enabled='true'
        $env:Checks__Enabled='false'
        $env:Auth__SigningKey=[Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(64))
        $env:ConnectionStrings__DevShield=$env:ConnectionStrings__Hangfire='Host=127.0.0.1;Port=55935;Database=devshield;Username=devshield'
        Set-Location "$Package/api"
        dotnet DevShield.API.dll migrate *> "$test/migration.log"
        python "$Package/role.py" $rolefile | & "$Bin/psql.exe" -Xq -v ON_ERROR_STOP=1 *> "$test/role.log"
        $env:PGUSER='devshield_runtime'
        $env:PGPASSWORD=$role
        $env:ConnectionStrings__DevShield=$env:ConnectionStrings__Hangfire='Host=127.0.0.1;Port=55935;Database=devshield;Username=devshield_runtime;Application Name=DevShieldAPI'
        $tables=& "$Bin/psql.exe" -XAt -c "SELECT tablename FROM pg_tables WHERE schemaname='public' AND tablename <> '__EFMigrationsHistory'"
        $history=& "$Bin/psql.exe" -XAt -c 'SELECT "MigrationId" FROM "__EFMigrationsHistory"'
        if (Compare-Object $tables (Get-Content "$Package/tables.txt")) {throw 'Unexpected tables'}
        if (Compare-Object $history (Get-Content "$Package/migrations.txt")) {throw 'Unexpected migrations'}
        Write-Output "Verified $($tables.Count) tables and $($history.Count) migrations"
        $env:ASPNETCORE_URLS='http://127.0.0.1:55936'
        $api=Start-Process dotnet -ArgumentList 'DevShield.API.dll' -WindowStyle Hidden -PassThru -RedirectStandardOutput "$test/api.log" -RedirectStandardError "$test/error.log"
        try {
            for ($i=0;$i -lt 25;$i++){
                Start-Sleep -Seconds 1
                if($api.HasExited){throw 'API exited'}
                try { $health=Invoke-RestMethod 'http://127.0.0.1:55936/health' -TimeoutSec 4 } catch {continue}
                if($health -eq 'Healthy'){break}
            }
            if($health -ne 'Healthy'){throw 'Health failed'}
            $sessions=& "$Bin/psql.exe" -XAt -c "SELECT count(*) FROM pg_stat_activity WHERE usename='devshield_runtime' AND application_name='DevShieldAPI'"
            if([int]$sessions -lt 1){throw 'No runtime sessions'}
            $me=Invoke-WebRequest 'http://127.0.0.1:55936/api/v1/auth/me' -SkipHttpErrorCheck
            $login=Invoke-WebRequest 'http://127.0.0.1:55936/api/v1/auth/github' -SkipHttpErrorCheck -MaximumRedirection 0
            if($me.StatusCode -ne 401 -or $login.StatusCode -ne 503){throw 'Unexpected auth response'}
            Write-Output "Health $health, runtime sessions present, anonymous 401, OAuth disabled 503"
        } finally { if(!$api.HasExited){ Stop-Process -InputObject $api } }
    } finally { & "$Bin/pg_ctl.exe" -D $pg -m fast -w stop }
} finally {
    Remove-Item -LiteralPath $rolefile,$pwfile
    Write-Output "Rehearsal logs in $test"
}
