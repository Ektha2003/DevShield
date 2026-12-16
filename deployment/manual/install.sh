#!/usr/bin/env bash
# Initial deployment only. Run as root from the verified, root-owned release.
set +x
set -Eeuo pipefail
umask 077
stage=preflight
trap 'rc=$?; echo "Installation stopped during $stage (line $LINENO, exit $rc)." >&2; exit "$rc"' ERR
[[ $# == 0 || ( $# == 1 && $1 == --resume-build ) ]]
cd "$(dirname "$0")"
base=/opt/devshield
pg=devshield-postgres
network=devshield_devshield_network
apache=/www/server/apache/bin/apachectl
vhost=/www/server/panel/vhost/apache/zz-devshield-test.conf
site=/www/wwwroot/devshield
runtime=$base/secrets/runtime.env
host=$(cat public-host)
release=$(cat revision)
[[ $EUID == 0 && $PWD == "$base/backend/$release" && $release =~ ^[a-f0-9]{12}$ ]]
[[ $(stat -c %u:%a .) == 0:700 ]]
unset POSTGRES_USER POSTGRES_DB POSTGRES_PASSWORD RUNTIME_PASSWORD SIGNING_KEY
[[ $host =~ ^[0-9]+\.[0-9]+\.[0-9]+\.[0-9]+$ ]]
[[ $(stat -c %u:%a "$base/.env") == 0:600 && ! -L $base/.env ]]
[[ $(stat -c %u:%a "$base/secrets") == 0:700 && $(stat -c %u:%a "$base/backups") == 0:700 ]]
[[ ! -e $vhost && ! -L $vhost && ! -e $site && ! -L $site && ! -e $runtime && ! -e $base/secrets/data-protection ]]
[[ -z $(ss -H -lnt '( sport = :5080 or sport = :8081 or sport = :5432 )') ]]
[[ -z $(docker ps -aq --filter label=com.docker.compose.project=devshield-manual) ]]
[[ $(docker info --format '{{.ServerVersion}}' | cut -d. -f1) -ge 28 ]]
[[ $(docker inspect -f '{{.State.Health.Status}}' "$pg") == healthy ]]
[[ -z $(docker port "$pg") ]]
docker inspect -f '{{range .Mounts}}{{println .Name}}{{end}}' "$pg" | grep -Fxq devshield_postgres_data
docker inspect -f '{{range (index .NetworkSettings.Networks "devshield_devshield_network").Aliases}}{{println .}}{{end}}' "$pg" | grep -Fxq postgres
[[ $(docker network inspect -f '{{.Driver}}' "$network") == bridge ]]
gateway=$(docker network inspect -f '{{(index .IPAM.Config 0).Gateway}}' "$network")
[[ $gateway =~ ^[0-9]+\.[0-9]+\.[0-9]+\.[0-9]+$ ]]
db() { docker exec -i "$pg" psql -XAtq -v ON_ERROR_STOP=1 -U devshield -d devshield "$@"; }
[[ $(db -c 'SHOW server_version_num') == 17* ]]
empty_database() {
    [[ $(db -c "SELECT count(*) FROM pg_tables WHERE schemaname IN ('public','hangfire')") == 0 ]]
}
empty_database
[[ $(db -c "SELECT count(*) FROM pg_roles WHERE rolname='devshield_runtime'") == 0 ]]
"$apache" -t
echo "Initial state verified."
stage=backup
backup=$base/backups/pre-$release
if [[ ${1:-} == --resume-build ]]; then
    [[ -d $backup && ! -L $backup && -s $backup/db.dump && -s $backup/db.list ]]
    [[ ! -e $backup/migrate.log && ! -e $backup/grants.log ]]
    cmp -s "$base/.env" "$backup/.env"
    cmp -s "$base/docker-compose.yml" "$backup/docker-compose.yml"
    cmp -s /www/server/apache/conf/httpd.conf "$backup/httpd.conf"
    docker exec -i "$pg" pg_restore -l < "$backup/db.dump" > /dev/null
    echo "Existing backup and unchanged configuration verified."
else
    mkdir "$backup"
    cp -p "$base/.env" "$base/docker-compose.yml" "$backup/"
    cp -p /www/server/apache/conf/httpd.conf "$backup/"
    docker exec "$pg" pg_dump -U devshield -d devshield -Fc > "$backup/db.dump"
    docker exec -i "$pg" pg_restore -l < "$backup/db.dump" > "$backup/db.list"
    test -s "$backup/db.list"
fi
echo "Database backup and configuration snapshots ready."
stage=configuration
logs=$backup
if [[ ${1:-} == --resume-build ]]; then
    logs=$(mktemp -d "$backup/retry.XXXXXXXX")
    if grep -Fq 'libatomic.so.1' "$backup/build.log" 2>/dev/null; then
        echo "Original build log mentions libatomic.so.1."
    fi
fi
echo "Private diagnostics in $logs"
export RELEASE="$release" PUBLIC_HOST="$host" BRIDGE_GATEWAY="$gateway"
# A temporary file allows a failed build to be retried before touching the database.
tmp=$(mktemp "$base/secrets/bootstrap.XXXXXXXX")
trap 'rm -f -- "$tmp"' EXIT
printf 'RELEASE=%s\nPUBLIC_HOST=%s\nBRIDGE_GATEWAY=%s\nRUNTIME_PASSWORD=%s\nSIGNING_KEY=%s\n' \
    "$release" "$host" "$gateway" "$(openssl rand -hex 32)" "$(openssl rand -hex 64)" > "$tmp"
compose() {
    docker compose --env-file "$base/.env" --env-file "$settings" -f compose.yaml "$@"
}
settings=$tmp
# Never echo interpolated Compose output. Check the target before any migration.
compose --profile maintenance config --format json 2>"$logs/config.log" | python3 -c '
import json, sys
s=json.load(sys.stdin)["services"]
if set(s)!={"api","migrate"}: sys.exit(1)
m=s["migrate"]["environment"]
a=s["api"]["environment"]
if m["ConnectionStrings__DevShield"]!="Host=postgres;Port=5432;Database=devshield;Username=devshield;Timeout=5": sys.exit(1)
if "Database=devshield;Username=devshield_runtime;" not in a["ConnectionStrings__DevShield"]: sys.exit(1)
if len(a["PGPASSWORD"])!=64 or len(a["Auth__SigningKey"])!=128: sys.exit(1)
'
stage=image-build
# Only non-secret build inputs need to be readable by the unprivileged image user.
chmod -R u=rwX,go=rX api analyzer
if ! compose build api > "$logs/build.log" 2>&1; then
    grep -Eio 'libatomic\.so\.1|failed to fetch anonymous token|failed to resolve source metadata|too many requests|toomanyrequests|no space left|network is unreachable|i/o timeout|connection refused|exec format error|exit code: [0-9]+|npm (err!|error) code [A-Z0-9_]+' "$logs/build.log" | tail -8 || true
    echo "API image build failed. No migration attempted." >&2
    exit 1
fi
stage=migration
empty_database
[[ ! -e $runtime ]]
echo "Runtime image built. Applying migrations."
mv "$tmp" "$runtime"
settings=$runtime
compose --profile maintenance run --rm --no-deps migrate > "$logs/migrate.log" 2>&1
bash verify.sh schema
stage=runtime-role
# Only the password verifier crosses psql. No password in shell arguments or SQL.
python3 role.py "$runtime" | db > "$logs/grants.log" 2>&1
stage=api
install -d -o 1654 -g 1654 -m 700 "$base/secrets/data-protection"
compose up -d --no-build --no-deps api
bash verify.sh api
stage=apache
install -d -m 755 "$site"
cp -R site/. "$site/"
find "$site" -type d -exec chmod 755 {} +
find "$site" -type f -exec chmod 644 {} +
sed "s/__HOST__/$host/g" http.conf > "$vhost"
if ! "$apache" -t || ! "$apache" -k graceful; then
    mv "$vhost" "$backup/rejected.conf"
    "$apache" -t
    exit 1
fi
sleep 3
stage=verification
bash verify.sh
echo "HTTP test deployment complete. Do not use credentials on HTTP."
