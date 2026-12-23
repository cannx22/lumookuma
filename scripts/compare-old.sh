#!/usr/bin/env bash
# Eski ve yeni hesaplamayı karşılaştırır. Eski proje değiştirilmez: gereken kısım git dışındaki .local/eski altına kopyalanır.
# 5000 senaryo yaklaşık bir dakika sürer.
# Kullanım: ESKI_PROJE=/yol/FNFMeterStats-main scripts/compare-old.sh [adet] [--altin]   (--altin: kayıtlı beklenen sonuçları yeniler)
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"; cd "$ROOT"
OLD="${ESKI_PROJE:?ESKI_PROJE eski proje klasörünü göstermelidir}"; N="${1:-5000}"; W=.local/eski
win() { cygpath -m "$1" 2>/dev/null || echo "$1"; }
dotnet build src/Lumo.Billing -c Release -v q -nologo
DLL="$(win "$ROOT/src/Lumo.Billing/bin/Release/net10.0/Lumo.Billing.dll")"
for v in orijinal duzeltilmis; do
  mkdir -p $W/$v/EskiKarsilastirma
  tar -C "$OLD/src" --exclude=bin --exclude=obj -cf - FNFMeterStats.Domain | tar -C $W/$v -xf -
  cp tools/EskiKarsilastirma/* $W/$v/EskiKarsilastirma/
done
# Onaylı iki düzeltme (CLAUDE.md, madde 1 ve 2) yalnızca bu geçici kopyaya uygulanır.
D=$W/duzeltilmis/FNFMeterStats.Domain/Resellers/Billing
sed -i 's/meter\.MeterSharingTypeManipulationRate?\.Value ?? manipulationRate/meter.MeterSharingTypeManipulationRate?.Value \/ 100d ?? manipulationRate/; s/manipulationRates\.Average()/manipulationRates.Average() \/ 100d/' $D/IBillingTermCalculator.cs
[ "$(grep -c '/ 100d' $D/IBillingTermCalculator.cs)" = 4 ] || { echo "Düzeltme beklenen 3 satıra uygulanamadı"; exit 1; }
sed -i '/void AddGasManipulation(double amount)/,/}/{/ThrowIfNegative(amount)/d}' $D/BillingTerm.cs
if grep -A3 'void AddGasManipulation(double amount)' $D/BillingTerm.cs | grep -q ThrowIfNegative; then echo "Eksi fark düzeltmesi uygulanamadı"; exit 1; fi
run() {
  dotnet build $W/$1/EskiKarsilastirma -c Release -v q -nologo -p:LumoBilling="$DLL" -p:NuGetAudit=false -p:WarningLevel=0 > $W/$1.build.log 2>&1 || { grep "error" $W/$1.build.log | sort -u | head -15 > $W/$1.log; return 1; }
  dotnet $W/$1/EskiKarsilastirma/bin/Release/net10.0/EskiKarsilastirma.dll "$@" > $W/$1.log 2>&1
}
GOLD=(); [ "${2:-}" = --altin ] && GOLD=("$(win "$ROOT/tests/Lumo.Tests/Billing/eski-sonuclar.json.gz")")
run orijinal "$N" "$OLD/docs" & A=$!
run duzeltilmis "$N" "$OLD/docs" ${GOLD[@]+"${GOLD[@]}"} & B=$!
R=0; wait $A || R=1; wait $B || R=1
for v in orijinal duzeltilmis; do echo "=== Eski kod: $v"; cat $W/$v.log; done
exit $R
