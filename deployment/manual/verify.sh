#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")"
db() {
    docker exec devshield-postgres psql -XAtq -v ON_ERROR_STOP=1 -U devshield -d devshield -c "$1"
}
diff -u migrations.txt <(db 'SELECT "MigrationId" FROM public."__EFMigrationsHistory"' | LC_ALL=C sort)
diff -u tables.txt <(db "SELECT tablename FROM pg_tables WHERE schemaname='public' AND tablename <> '__EFMigrationsHistory'" | LC_ALL=C sort)
[[ $(db "SELECT to_regclass('hangfire.job') IS NOT NULL") == t ]]
echo "Verified EF history, public tables and Hangfire."
if [[ ${1:-} == schema ]]; then exit 0; fi
host=$(cat public-host)
for step in {1..30}; do
    if [[ $(curl -s --max-time 5 -H "Host: $host" http://127.0.0.1:5080/health || true) == Healthy ]]; then
        break
    fi
    sleep 2
done
[[ $(curl -fsS --max-time 6 -H "Host: $host" http://127.0.0.1:5080/health) == Healthy ]]
[[ $(db "SELECT EXISTS (SELECT FROM pg_stat_activity WHERE datname='devshield' AND usename='devshield_runtime' AND application_name='DevShieldAPI')") == t ]]
[[ $(docker port devshield-manual-api-1 8080/tcp) == '127.0.0.1:5080' ]]
[[ -z $(docker port devshield-postgres) ]]
echo "Healthy runtime connected as devshield_runtime on VPS. Ports verified."
if [[ ${1:-} == api ]]; then exit 0; fi
edge() { curl -sS --max-time 8 -H "Host: $host:8081" "http://127.0.0.1:8081$1" "${@:2}"; }
for path in / /app /app/repositories /docs; do
    edge "$path" -f | cmp - site/index.html
done
[[ $(edge /health -f) == Healthy ]]
[[ $(edge /api/v1/auth/me -o /dev/null -w '%{http_code}') == 401 ]]
for path in /api/v1/auth/github /api/webhooks/github /hubs/analysis; do
    [[ $(edge "$path" -o /dev/null -w '%{http_code}') == 403 ]]
done
echo "Verified SPA, API and HTTP restrictions."
