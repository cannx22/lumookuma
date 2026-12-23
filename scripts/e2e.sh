#!/usr/bin/env bash
# Üretim derlemesini temiz bir veritabanıyla açar ve tarayıcı testlerini (masaüstü + telefon) çalıştırır.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"; cd "$ROOT"
BIN="${PG_BIN:-/c/Program Files/PostgreSQL/16/bin}"
scripts/dev-db.sh start >/dev/null
(cd web && npm run build >/dev/null) & W=$!
dotnet build src/Lumo.Api -c Release -v q -nologo & D=$!
"$BIN/dropdb" -h 127.0.0.1 -p 54329 -U lumo --if-exists --force lumo_e2e 2>/dev/null
"$BIN/createdb" -h 127.0.0.1 -p 54329 -U lumo lumo_e2e
wait $W; wait $D
export ASPNETCORE_ENVIRONMENT=Production ASPNETCORE_CONTENTROOT="$(cygpath -m "$ROOT/src/Lumo.Api" 2>/dev/null || echo "$ROOT/src/Lumo.Api")" ASPNETCORE_URLS=http://127.0.0.1:5081 ASPNETCORE_WEBROOT="$(cygpath -m "$ROOT/web/dist" 2>/dev/null || echo "$ROOT/web/dist")"
export DATABASE_URL="Host=127.0.0.1;Port=54329;Database=lumo_e2e;Username=lumo" PUBLIC_URL=http://127.0.0.1:5081
export APP_SECRET=yalnizca-e2e-testi-icin-kullanilan-deger ADMIN_EMAIL=admin@e2e.test ADMIN_PASSWORD=Gecici-Sifre1 AUTH_RATE_LIMIT=1000
mkdir -p .local
dotnet src/Lumo.Api/bin/Release/net10.0/Lumo.Api.dll > .local/e2e-api.log 2>&1 & A=$!
trap 'kill $A 2>/dev/null || true' EXIT
for _ in $(seq 1 60); do curl -sf http://127.0.0.1:5081/health >/dev/null && break; sleep 0.5; done
J=.local/e2e-cookie; H=(-s -f -H 'X-Lumo: 1' -H 'Content-Type: application/json' -c $J -b $J)
curl "${H[@]}" -d '{"email":"admin@e2e.test","password":"Gecici-Sifre1"}' http://127.0.0.1:5081/api/v1/auth/login >/dev/null
curl "${H[@]}" -d '{"currentPassword":"Gecici-Sifre1","newPassword":"Kalici-Sifre1"}' http://127.0.0.1:5081/api/v1/auth/change-password
(cd web && npx playwright test "$@")
