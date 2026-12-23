#!/usr/bin/env bash
# Builds everything if needed and starts Farwake. Extra arguments go to the server, e.g. --Urls=http://0.0.0.0:5280
set -eu
cd "$(dirname "$0")"
[ -d client/node_modules ] || (cd client && npm ci --no-audit --no-fund)
(cd client && npm run build)
exec dotnet run --project src/Farwake.Server -c Release -- "$@"
