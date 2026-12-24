#!/usr/bin/env bash
# Builds once, then runs a test project without restoring. Usage: ./test.sh sim|server [filter]
# "sim" without a filter runs the quick rules tests and the long simulations side by side; every test still runs.
set -u
case "${1:-sim}" in sim) P=Farwake.Sim.Tests;; server) P=Farwake.Server.Tests;; *) echo "sim or server"; exit 2;; esac
LOG=$(mktemp -d); trap 'rm -rf "$LOG"' EXIT
dotnet build "tests/$P" --no-restore -v q --nologo -clp:NoSummary > "$LOG/build" 2>&1 < /dev/null; code=$?
if [ $code -ne 0 ]; then grep -E "error" "$LOG/build" | sort -u | head -30; exit $code; fi
echo "built in ${SECONDS}s"
run() { dotnet vstest "tests/$P/bin/Debug/net10.0/$P.dll" ${2:+--TestCaseFilter:"$2"} > "$LOG/$1" 2>&1 < /dev/null; }
show() {
  grep -E '\[FAIL\]' "$LOG/$1" | sed 's/^\[[^]]*\] *//' | cut -c1-200
  grep -vE '^\s*$|^VSTest|^Copyright|^Starting|^A total|\[FAIL\]' "$LOG/$1" | cut -c1-400 | tail -${LINES_MAX:-60}
}
if [ "$P" = Farwake.Sim.Tests ] && [ -z "${2:-}" ]; then
  run long 'FullyQualifiedName~LongRun' & L=$!
  run quick 'FullyQualifiedName!~LongRun'; code=$?
  wait $L || code=$?
  show quick; show long
else run all "${2:-}"; code=$?; show all; fi
echo "exit $code after ${SECONDS}s"; exit $code
