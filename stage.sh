#!/usr/bin/env bash
# Copies the built server and client to .stage/<name>, so a running server never blocks a build.
#   ./stage.sh <name>          copy only
#   ./stage.sh <name> <port>   copy, then run there with its own throwaway data folder
set -eu
cd "$(dirname "$0")"
D=".stage/$1"; mkdir -p "$D"
cp -ru src/Farwake.Server/bin/Debug/net10.0/. "$D/"
rm -rf "$D/wwwroot"; cp -r src/Farwake.Server/wwwroot "$D/wwwroot"
[ $# -lt 2 ] && exit 0
cd "$D"; exec dotnet Farwake.Server.dll --contentRoot . --Urls="http://localhost:$2" --Farwake:DataDir=./data --Farwake:RateLimitFactor=100
