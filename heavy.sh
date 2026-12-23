#!/usr/bin/env bash
# One heavy command at a time on this machine, whoever asks. Usage: ./heavy.sh <command...>
# The lock is shared by every clone. A lock older than 10 minutes belongs to something that died.
L="${LOCALAPPDATA:-/tmp}/farwake-heavy.lock"
until mkdir "$L" 2>/dev/null; do
  [ -n "$(find "$L" -maxdepth 0 -mmin +10 2>/dev/null)" ] && rmdir "$L" 2>/dev/null
  sleep 2
done
trap 'rmdir "$L" 2>/dev/null' EXIT
"$@" < /dev/null
