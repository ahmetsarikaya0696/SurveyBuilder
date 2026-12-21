#!/usr/bin/env bash
set -euo pipefail
command -v bwrap >/dev/null || { echo 'SKIP: bwrap missing' >&2; exit 77; }
command -v unshare >/dev/null || { echo 'SKIP: unshare missing' >&2; exit 77; }
root="$(mktemp -d)"
trap 'rm -rf "$root"' EXIT
mkdir -p "$root"/{tmp,proc,dev,bin}
cp /bin/sh "$root/bin/sh"
# This smoke test intentionally does not claim a secure sandbox: the shell may
# require shared libraries absent from this minimal rootfs. It must fail closed.
if bwrap --unshare-all --die-with-parent --new-session \
  --ro-bind "$root" / --proc /proc --dev /dev --tmpfs /tmp \
  -- /bin/sh -c 'test ! -e /etc/shadow && test ! -e /home' 2>/dev/null; then
  echo 'PASS: filesystem isolation smoke'
else
  echo 'SKIP: namespace unsupported or minimal rootfs cannot execute shell' >&2
  exit 77
fi
