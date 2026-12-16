#!/usr/bin/env bash
# Operator-run HTTPS cutover. Run from the verified release after the HTTP smoke test.
set +x
set -Eeuo pipefail
umask 077
stage=preflight
trap 'echo "Stopped during $stage at line $LINENO." >&2' ERR
host=${1:?Pass the approved DNS hostname}
base=/opt/devshield
ctl=/www/server/apache/bin/apachectl
vhosts=/www/server/panel/vhost/apache
http=$vhosts/zzzz-devshield-acme.conf
https=$vhosts/zzzz-devshield-https.conf
testsite=$vhosts/zz-devshield-test.conf
runtime=$base/secrets/runtime.env
challenge=$base/acme
tls=$base/tls
certbot=certbot/certbot@sha256:dcbbd3a80e18b7f36b2c901ccacf48902a6403feab191f8cc9807a106bd0b52c
[[ $EUID == 0 && $host =~ ^[a-z0-9][a-z0-9.-]*\.[a-z]{2,}$ && $host != *..* ]]
[[ $PWD == "$base/backend/$(cat revision)" && $(stat -c %u:%a .) == 0:700 ]]
[[ -f $testsite && ! -L $testsite && ! -e $http && ! -L $http && ! -e $https && ! -L $https ]]
[[ $(stat -c %u:%a "$runtime") == 0:600 && ! -L $runtime ]]
[[ ! -L $tls && ! -L $challenge && ! -e $base/secrets/github.env ]]
[[ ! -d $tls || -f $tls/.devshield-managed ]]
[[ ! -d $challenge || -f $challenge/.devshield-managed ]]
exec 9> .manual-install.lock
flock -n 9
unset PUBLIC_HOST RELEASE BRIDGE_GATEWAY POSTGRES_DB POSTGRES_USER POSTGRES_PASSWORD SIGNING_KEY RUNTIME_PASSWORD
dc() { docker compose --env-file "$base/.env" --env-file "$runtime" -f compose.yaml "$@"; }
old=$(cat public-host)
[[ $old =~ ^[0-9]+\.[0-9]+\.[0-9]+\.[0-9]+$ ]]
grep -Fxq "PUBLIC_HOST=$old" "$runtime"
sed "s/__HOST__/$old/g" http.conf | cmp -s - "$testsite"
bash verify.sh
"$ctl" -t
backup=$(mktemp -d "$base/backups/https.XXXXXXXX")
echo "Private HTTPS backup: $backup"
cp -p "$testsite" "$runtime" public-host /www/server/apache/conf/httpd.conf "$backup/"
"$ctl" -S > "$backup/before" 2>&1
# Refuse to take over an existing ServerName, ServerAlias or wildcard.
python3 - "$backup/before" "$host" <<'PY'
import fnmatch, re, sys
text = open(sys.argv[1]).read()
names = re.findall(r'(?:namevhost|server|alias|\*:80|\*:443)\s+(\S+)', text, re.I)
if any(fnmatch.fnmatchcase(sys.argv[2], item.lower().rstrip('.')) for item in names):
    sys.exit("Existing Apache name or wildcard matches. Stopping.")
PY
# Verify that *:80 and *:443 still have the same first site after including the new files.
defaults() {
    awk '/^\*:(80|443)[[:space:]]/ {port=$1; if ($2!="is") {print port,$2; port=""}; next}
        port && /default server/ {print port,$3; port=""}' "$1" | sort
}
defaults "$backup/before" > "$backup/defaults"
[[ $(wc -l < "$backup/defaults") == 2 ]] || { echo 'Cannot verify both existing default sites. Stopping.'; exit 1; }
reload() {
    "$ctl" -t || return 1
    "$ctl" -S > "$backup/after" 2>&1 || return 1
    defaults "$backup/after" | cmp -s - "$backup/defaults" || { echo 'Default vhost would change.'; return 1; }
    "$ctl" -k graceful
}
phase=none
probe=
restore() {
    rc=$?
    trap - EXIT
    set +e
    if [[ -n $probe ]]; then rm -f -- "$probe"; fi
    if ((rc != 0)); then
        echo "HTTPS stopped at $stage. Restoring DevShield settings."
        if [[ $phase != none ]]; then
            if [[ -e $http ]]; then mv "$http" "$backup/rejected-http"; fi
            if [[ -e $https ]]; then mv "$https" "$backup/rejected-https"; fi
            if [[ ! -e $testsite ]]; then cp -p "$backup/zz-devshield-test.conf" "$testsite"; fi
            reload || echo 'Apache recovery requires operator review.'
        fi
        if [[ $phase == api ]]; then
            cp -p "$backup/runtime.env" "$runtime"
            cp -p "$backup/public-host" public-host
            dc up -d --no-build --no-deps api || echo 'API recovery requires operator review.'
        fi
    fi
    exit "$rc"
}
trap restore EXIT
stage=certificate-client
install -d -m 700 "$tls" "$tls/conf" "$tls/work" "$tls/log"
install -d -m 755 "$challenge" "$challenge/.well-known" "$challenge/.well-known/acme-challenge"
touch "$tls/.devshield-managed" "$challenge/.devshield-managed"
acme() {
    docker run --rm -it -v "$tls/conf:/etc/letsencrypt" -v "$tls/work:/var/lib/letsencrypt" \
        -v "$tls/log:/var/log/letsencrypt" -v "$challenge:/webroot" "$certbot" "$@"
}
acme --version
stage=challenge-vhost
phase=http
cat > "$http" <<EOF
<VirtualHost *:80>
    ServerName $host
    DocumentRoot "$challenge"
    <Directory "$challenge">
        Options -Indexes -ExecCGI -Includes
        AllowOverride None
        Require all granted
    </Directory>
    CustomLog /dev/null common
</VirtualHost>
EOF
reload
sleep 2
stage=challenge-probe
token=$(openssl rand -hex 16)
probe=$challenge/.well-known/acme-challenge/$token
echo "$token" > "$probe"
chmod 644 "$probe"
# The system hostname can resolve to loopback via /etc/hosts. Test public DNS records explicitly.
mapfile -t addresses < <( { dig +short A "$host"; dig +short AAAA "$host"; } | grep -E '^[0-9a-f.:]+$')
[[ ${#addresses[@]} -gt 0 ]]
for ip in "${addresses[@]}"; do
    if [[ $ip == *:* ]]; then ip="[$ip]"; fi
    [[ $(curl --max-time 10 --resolve "$host:80:$ip" -fsS "http://$host/.well-known/acme-challenge/$token") == "$token" ]]
done
echo 'Challenge path works. Review any Certbot prompts in this terminal.'
stage=certificate
acme certonly --webroot -w /webroot --cert-name "$host" -d "$host" --keep-until-expiring
stage=tls-vhost
sed -e "s/__HOST__/$host/g" -e "s|/etc/letsencrypt/live/|$tls/conf/live/|g" https.conf > "$https"
reload
sleep 2
probe_https() { curl --resolve "$host:443:127.0.0.1" --max-time 10 -fsS "https://$host$1"; }
probe_https / | cmp -s - site/index.html
stage=api-host
phase=api
sed "s/^PUBLIC_HOST=.*/PUBLIC_HOST=$host/" "$backup/runtime.env" > "$runtime"
echo "$host" > public-host
dc config --quiet
dc up -d --no-build --no-deps api
bash verify.sh api
stage=tls-health
[[ $(probe_https /health) == Healthy ]]
probe_https /app/repositories | cmp -s - site/index.html
[[ $(curl --resolve "$host:443:127.0.0.1" --max-time 10 -sS -o /dev/null -w '%{http_code}' "https://$host/api/v1/auth/me") == 401 ]]
stage=close-test-listener
sed -i "/<\/VirtualHost>/i\    RewriteEngine On\n    RewriteCond %{REQUEST_URI} !^/[.]well-known/acme-challenge/\n    RewriteRule ^ https://$host%{REQUEST_URI} [R=308,L]" "$http"
mv "$testsite" "$backup/disabled-8081.conf"
reload
sleep 3
[[ $(probe_https /health) == Healthy ]]
[[ $(curl --resolve "$host:80:127.0.0.1" --max-time 10 -sS -o /dev/null -w '%{http_code}' "http://$host/") == 308 ]]
[[ $(curl --resolve "$host:80:127.0.0.1" --max-time 10 -fsS "http://$host/.well-known/acme-challenge/$token") == "$token" ]]
[[ -z $(ss -H -lnt 'sport = :8081') ]]
echo "HTTPS validated. Testing listener closed. GitHub credentials remain disabled."
