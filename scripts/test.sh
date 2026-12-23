#!/usr/bin/env bash
# Tüm sunucu testlerini derler ve birbirinden bağımsız gruplar halinde aynı anda çalıştırır.
# Kullanım: scripts/test.sh [grup ...]   (gruplar: test sınıfı adları; boşsa hepsi)
set -uo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"; cd "$ROOT"; mkdir -p .local/test
scripts/dev-db.sh start >/dev/null
dotnet build tests/Lumo.Tests -v q -nologo 2>&1 | grep -E "error|warning" | sort -u | head -30
[ "${PIPESTATUS[0]}" = 0 ] || exit 1
if [ $# -gt 0 ]; then G=("$@"); else mapfile -t G < <(grep -rhoE "public class \w+Tests" tests/Lumo.Tests --include=*.cs | awk '{print $3}'); fi
P=()
for g in "${G[@]}"; do timeout 150 dotnet test tests/Lumo.Tests --no-build -nologo --filter "FullyQualifiedName~.$g" > ".local/test/$g.log" 2>&1 & P+=($!); done
R=0
for i in "${!G[@]}"; do
  if wait "${P[$i]}"; then grep -hE "Passed!|Başarılı!|No test" ".local/test/${G[$i]}.log" | sed "s/^/${G[$i]}: /"
  else R=1; echo "=== ${G[$i]} BAŞARISIZ"; grep -vE "^\s+at (Xunit|System|Microsoft|Npgsql)|^\s*---|^\s*$" ".local/test/${G[$i]}.log" | cut -c1-300 | tail -45; fi
done
exit $R
