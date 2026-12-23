#!/usr/bin/env bash
# Builds once, then runs a test project without restoring. Usage: ./test.sh sim|server [filter]
set -u
case "${1:-sim}" in sim) P=Farwake.Sim.Tests;; server) P=Farwake.Server.Tests;; *) echo "sim or server"; exit 2;; esac
LOG=$(mktemp)
dotnet build "tests/$P" --no-restore -v q --nologo -clp:NoSummary > "$LOG" 2>&1 < /dev/null; code=$?
if [ $code -ne 0 ]; then grep -E "error" "$LOG" | sort -u | head -30; exit $code; fi
echo "built in ${SECONDS}s"
dotnet vstest "tests/$P/bin/Debug/net10.0/$P.dll" ${2:+--TestCaseFilter:"$2"} > "$LOG" 2>&1 < /dev/null; code=$?
grep -vE '^\s*$|^VSTest|^Copyright|^Starting|^A total' "$LOG" | cut -c1-400 | tail -${LINES_MAX:-60}
echo "exit $code after ${SECONDS}s"; exit $code
