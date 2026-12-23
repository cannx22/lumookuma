#!/usr/bin/env bash
# Yerel geliştirme veritabanı. Yalnızca 127.0.0.1:54329 dinler; mevcut PostgreSQL kurulumunun verisine dokunmaz.
# Kullanım: scripts/dev-db.sh start | stop | status
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
BIN="${PG_BIN:-/c/Program Files/PostgreSQL/16/bin}"
DATA="$ROOT/.local/pgdata"
case "${1:-start}" in
  start)
    if [ ! -f "$DATA/PG_VERSION" ]; then
      mkdir -p "$ROOT/.local"
      "$BIN/initdb" -D "$DATA" -U lumo -A trust -E UTF8 --locale=C >/dev/null
      printf "\nport = 54329\nlisten_addresses = '127.0.0.1'\n" >> "$DATA/postgresql.conf"
    fi
    "$BIN/pg_ctl" -D "$DATA" status >/dev/null 2>&1 || "$BIN/pg_ctl" -D "$DATA" -l "$ROOT/.local/pg.log" -w start >/dev/null 2>&1 </dev/null
    "$BIN/psql" -h 127.0.0.1 -p 54329 -U lumo -d postgres -tAc "select 1 from pg_database where datname='lumo_dev'" | grep -q 1 \
      || "$BIN/createdb" -h 127.0.0.1 -p 54329 -U lumo lumo_dev
    echo "Veritabanı hazır: 127.0.0.1:54329/lumo_dev" ;;
  stop) "$BIN/pg_ctl" -D "$DATA" -m fast stop ;;
  status) "$BIN/pg_ctl" -D "$DATA" status ;;
esac
