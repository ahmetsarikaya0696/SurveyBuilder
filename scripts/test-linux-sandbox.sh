#!/usr/bin/env bash
set -euo pipefail
command -v bwrap >/dev/null || { echo 'FAIL: bwrap missing' >&2; exit 1; }
# Diagnostic only: host /usr and library mounts are used for a portable shell.
# Production worker MUST use the dedicated immutable rootfs instead.
args=(--unshare-all --die-with-parent --new-session
  --ro-bind /usr /usr --ro-bind /bin /bin
  --proc /proc --dev /dev --tmpfs /tmp)
for dir in /lib /lib64; do
  if [[ -d "$dir" ]]; then args+=(--ro-bind "$dir" "$dir"); fi
done
bwrap "${args[@]}" -- /bin/sh -c '
  test ! -e /etc/shadow
  test ! -e /home
  test ! -e /root
  test -d /tmp
'
echo 'PASS: namespace and filesystem visibility checks'
