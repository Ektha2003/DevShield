#!/usr/bin/env bash
# Exercise the pre-migration retry with temporary files and no real Docker or VPS.
set -euo pipefail
cd "$(dirname "$0")"
work=$(mktemp -d)
trap 'rm -rf -- "$work"' EXIT
mkdir -p "$work"/{backups/pre-release,secrets}
backup="$work/backups/pre-release"
for name in .env docker-compose.yml httpd.conf; do
    echo fixture > "$work/$name"
    cp "$work/$name" "$backup/$name"
done
echo fixture > "$backup/db.dump"
echo catalog > "$backup/db.list"
echo libatomic.so.1 > "$backup/build.log"
# Use the actual retry section, substituting only the Apache fixture path.
sed -n '/^stage=backup$/,/^export RELEASE=/{ /^export RELEASE=/!p; }' install.sh |
    sed 's|/www/server/apache/conf/httpd.conf|"$base/httpd.conf"|g' > "$work/retry.sh"
test -s "$work/retry.sh"
retry() (
    set -eu
    base=$work
    pg=fixture
    release=release
    docker() {
        [[ "$*" == "exec -i fixture pg_restore -l" ]] || exit 1
        grep -qx fixture
    }
    source "$work/retry.sh" --resume-build
    [[ $logs == "$backup"/retry.* && -d $logs ]]
)
reject() {
    # A conditional function call suppresses errexit, so use a separate Bash process.
    if bash -euc 'retry' > /dev/null 2>&1; then
        echo "Retry accepted unsafe state: $1" >&2
        exit 1
    fi
}
export work
export -f retry
bash -euc 'retry'
grep -qx libatomic.so.1 "$backup/build.log"
touch "$backup/migrate.log"
reject "migration started"
rm "$backup/migrate.log"
echo changed > "$work/.env"
reject "credentials changed"
cp "$backup/.env" "$work/.env"
echo invalid > "$backup/db.dump"
reject "invalid dump"
rm "$backup/db.dump"
reject "missing dump"
echo 'Pre-migration recovery checks passed.'
