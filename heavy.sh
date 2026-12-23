#!/usr/bin/env bash
# One heavy command at a time on this machine, first come first served. Usage: ./heavy.sh <command...>
# Each caller takes a ticket named by its start time. The oldest ticket whose process is alive goes next.
Q="${LOCALAPPDATA:-/tmp}/farwake-queue"; L="${LOCALAPPDATA:-/tmp}/farwake-heavy.lock"; mkdir -p "$Q"
T="$Q/$(date +%s%N)-$$"; echo $$ > "$T"
trap 'rm -f "$T"; [ -n "${HELD:-}" ] && rmdir "$L" 2>/dev/null' EXIT
trap 'exit 130' INT TERM
while :; do
  H=$(ls "$Q" | head -1)
  [ "$Q/$H" = "$T" ] && break
  kill -0 "${H##*-}" 2>/dev/null || rm -f "$Q/$H"
  sleep 1
done
# The lock directory also excludes anyone still running the older script.
until mkdir "$L" 2>/dev/null; do
  [ -n "$(find "$L" -maxdepth 0 -mmin +10 2>/dev/null)" ] && rmdir "$L" 2>/dev/null
  sleep 1
done
HELD=1
"$@" < /dev/null
