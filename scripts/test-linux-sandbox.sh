#!/usr/bin/env bash
set -euo pipefail
command -v bwrap >/dev/null || { echo 'FAIL: bwrap missing' >&2; exit 1; }
command -v timeout >/dev/null || { echo 'FAIL: timeout missing' >&2; exit 1; }

# Diagnostic test uses host runtime libraries mounted read-only to run /bin/sh.
# This is deliberately NOT the production rootfs or a production security audit.
args=(--unshare-all --die-with-parent --new-session
  --ro-bind /usr /usr --ro-bind /bin /bin
  --proc /proc --dev /dev --tmpfs /tmp)
for dir in /lib /lib64; do
  if [[ -d "$dir" ]]; then args+=(--ro-bind "$dir" "$dir"); fi
done

run() { timeout --kill-after=2s 8s bwrap "${args[@]}" -- /bin/sh -c "$1"; }

# Host secrets and home directories must not be visible.
run 'test ! -e /etc/shadow && test ! -e /home && test ! -e /root'
echo 'PASS: host paths are hidden'

# The worker must not be able to write to the immutable runtime.
run 'if touch /usr/survey-sandbox-must-not-write 2>/dev/null; then exit 1; fi'
echo 'PASS: runtime is read-only'

# Only private /tmp should be writable.
run 'echo isolated >/tmp/survey-test && test "$(cat /tmp/survey-test)" = isolated'
echo 'PASS: private temporary filesystem is writable'

# No network namespace interfaces other than loopback should be exposed.
run 'test ! -e /proc/net/route || ! grep -qE "^[[:space:]]*(eth|ens|enp|wlan)" /proc/net/route'
echo 'PASS: network interface isolation smoke'

echo 'PASS: Linux sandbox smoke checks (not a production certification)'
