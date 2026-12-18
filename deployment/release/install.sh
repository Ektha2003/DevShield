#!/bin/bash
# Run only as root from a verified, private copy. Never source deployment-account files.
set +x
set -Eeuo pipefail
umask 077
export PATH=/usr/sbin:/usr/bin:/sbin:/bin
stage=preflight
trap 'echo "Installation stopped at $stage line $LINENO."' ERR
cd "$(dirname "$0")"
[[ $EUID = 0 && "$(stat -c %u:%a .)" = 0:700 && "$(hostname -s)" = srv970847 ]]
user=devshield-release
release_uid=31072
home=/var/lib/devshield-release
program=/usr/local/sbin/devshield-release
policy=/etc/sudoers.d/devshield-release
delivery=/opt/devshield/delivery
[[ ! -e "$program" && ! -L "$program" && ! -e "$home" && ! -L "$home" ]]
[[ ! -e "$policy" && ! -L "$policy" && ! -e "$delivery" && ! -L "$delivery" ]]
if getent passwd "$user" >/dev/null || getent group "$user" >/dev/null; then echo 'Account already exists.'; exit 1; fi
# System UIDs may also own container processes and their persistent files.
if getent passwd "$release_uid" >/dev/null || getent group "$release_uid" >/dev/null ||
   ps -eo uid=,gid= | awk -v t="$release_uid" '$1==t || $2==t {used=1} END {exit !used}'; then
    echo 'Choose a free dedicated UID before installation.'
    exit 1
fi
[[ -x /usr/bin/sudo && -x /usr/sbin/visudo && -x /usr/bin/python3 ]]
[[ $(wc -l < release-ed25519.pub) = 1 ]]
grep -Exq 'ssh-ed25519 [A-Za-z0-9+/]{68}' release-ed25519.pub
ssh-keygen -lf release-ed25519.pub >/dev/null
stage=verification
visudo -c -q
sshd -t
python3 -IB test_release.py
python3 -IB receiver.py --preflight
stage=prepare
printf '%s ALL=(root) NOPASSWD: %s ""\n' "$user" "$program" > release.sudoers
visudo -c -q -f release.sudoers
printf 'restrict,command="/usr/bin/sudo -n %s" %s\n' "$program" "$(cat release-ed25519.pub)" > authorized_keys
install -d -o root -g root -m 700 "$delivery"
install -o root -g root -m 600 Dockerfile "$delivery/Dockerfile"
install -o root -g root -m 755 receiver.py "$program"
stage=account
useradd --system --uid "$release_uid" --user-group --no-create-home --home-dir "$home" --shell /bin/sh "$user"
install -d -o root -g root -m 755 "$home" "$home/.ssh"
install -o root -g root -m 440 release.sudoers "$policy"
visudo -c -q
stage=restrictions
[[ "$(id -Gn "$user")" = "$user" ]]
if runuser -u "$user" -- sudo -n -l "$program" --rollback >/dev/null 2>&1; then echo "Unexpected command rights"; exit 1; fi
runuser -u "$user" -- sudo -n -l "$program" >/dev/null
if runuser -u "$user" -- sudo -n -l /usr/bin/docker ps >/dev/null 2>&1; then echo "Unexpected Docker rights"; exit 1; fi
install -o root -g root -m 644 authorized_keys "$home/.ssh/authorized_keys"
echo 'Receiver installed. One forced command only. Current API and HTTPS healthy.'
