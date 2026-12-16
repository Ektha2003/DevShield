#!/usr/bin/env bash
# Only feed sample apachectl output to the two non-privileged guard functions.
set -euo pipefail
cd "$(dirname "$0")"
script=https-site.sh
guard=$(sed -n '/^import fnmatch, re, sys$/,/^PY$/{ /^PY$/!p; }' "$script")
[[ -n $guard ]]
source <(sed -n '/^defaults() {$/,/^}$/p' "$script")
before='*:80 is a NameVirtualHost
         default server first.test (/vhosts/first.conf:1)
         port 80 namevhost first.test (/vhosts/first.conf:1)
         port 80 namevhost second.test (/vhosts/second.conf:1)
                 alias alias.test
                 wild alias *.another.test
*:443 first.test (/vhosts/first.conf:9)'
after='*:443 is a NameVirtualHost
         default server first.test (/vhosts/first.conf:9)
         port 443 namevhost first.test (/vhosts/first.conf:9)
         port 443 namevhost new.test (/vhosts/last.conf:1)
*:80 is a NameVirtualHost
         default server first.test (/vhosts/first.conf:1)
         port 80 namevhost new.test (/vhosts/last.conf:8)'
python3 -c "$guard" /dev/stdin new.test <<< "$before"
for name in first.test second.test alias.test name.another.test; do
    if python3 -c "$guard" /dev/stdin "$name" <<< "$before" 2>/dev/null; then
        echo 'Conflict missed.' >&2
        exit 1
    fi
done
previous=$(defaults /dev/stdin <<< "$before")
[[ $(wc -l <<< "$previous") == 2 ]]
[[ $previous == "$(defaults /dev/stdin <<< "$after")" ]]
[[ $previous != "$(defaults /dev/stdin <<< "${after/first.test/other.test}")" ]]
echo "Apache exact name, alias, wildcard and default site guards passed."
