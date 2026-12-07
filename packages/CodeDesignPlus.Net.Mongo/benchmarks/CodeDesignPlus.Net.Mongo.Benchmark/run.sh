#!/usr/bin/env bash
# Corre el banco de la bandeja de salida (pendings/794) contra un motor: el despacho anterior (findAndModify de a uno y
# marca Sent) y el actual (reclamo por lotes, un envío por topic y borrado), con 1 y 4 despachadores.
#
# Uso: ./run.sh mongo|docdb [segundos]
#
# Motores locales:
#   docker run -d --name outbox-bench-mongo -p 27099:27017 mongo:8.0
#   docker run -d --name outbox-bench-docdb -p 10260:10260 ghcr.io/documentdb/documentdb/documentdb-local:latest \
#     --username bench --password bench794
set -u
cd "$(dirname "$0")"
ENGINE=$1
SECONDS_PER_RUN=${2:-60}
case $ENGINE in
  mongo) CONN="mongodb://localhost:27099" ;;
  docdb) CONN="mongodb://bench:bench794@localhost:10260/?tls=true&tlsInsecure=true&directConnection=true" ;;
  *) echo "engine must be mongo or docdb" >&2; exit 1 ;;
esac
dotnet build -c Release -nologo -v q >/dev/null || exit 1
BIN="bin/Release/net10.0/CodeDesignPlus.Net.Mongo.Benchmark.dll"
OUT="results-$ENGINE.jsonl"
run() { dotnet "$BIN" --conn "$CONN" --out "$OUT" --seconds "$SECONDS_PER_RUN" "$@" 2>&1 | grep -v "^seeded"; }
run --variant before --dispatchers 1
run --variant before --dispatchers 4
run --variant after --dispatchers 1
run --variant after --dispatchers 4
