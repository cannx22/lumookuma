#!/usr/bin/env bash
# Günde bir yedek alır (Türkiye saatiyle 03:00'ten sonra) ve eskileri siler. "simdi" ile çağrılırsa bir yedek alıp çıkar.
set -uo pipefail
DIR="${BACKUP_DIR:-/yedek}"; KEEP="${BACKUP_DAYS:-14}"; HOUR="${BACKUP_HOUR:-3}"
[[ "$KEEP" =~ ^[1-9][0-9]*$ ]] || { echo "BACKUP_DAYS 1 veya daha büyük bir sayı olmalı" >&2; exit 1; }

take() {
  local file="$DIR/lumo-$1.dump"
  # Yarım kalan yedek geçerli yedek gibi görünmesin: önce geçici ada yazılır, okunabildiği denetlenir.
  if pg_dump -Fc -f "$file.yarim" && pg_restore --list "$file.yarim" >/dev/null && mv "$file.yarim" "$file"; then
    echo "$(date -u +%FT%TZ) yedek alındı: $file ($(wc -c <"$file") bayt)"
    # Eskiler yalnızca yeni yedek sağlamsa silinir.
    find "$DIR" -maxdepth 1 -name 'lumo-*.dump' -mtime +"$((KEEP - 1))" -delete
  else
    echo "$(date -u +%FT%TZ) YEDEK ALINAMADI, yeniden denenecek" >&2
    [ -f "$file.yarim" ] && rm -- "$file.yarim"
    return 1
  fi
}

if [ "${1:-}" = simdi ]; then take "$(date -u +%Y-%m-%d-%H%M%S)"; exit $?; fi
trap 'exit 0' TERM INT
while true; do
  # Türkiye yıl boyu UTC+3'tür.
  day="$(date -u -d "+3 hours" +%Y-%m-%d)"; hour="$(date -u -d "+3 hours" +%-H)"
  if [ ! -f "$DIR/lumo-$day.dump" ] && { [ "$hour" -ge "$HOUR" ] || ! ls "$DIR"/lumo-*.dump >/dev/null 2>&1; }; then take "$day" || true; fi
  sleep 600 & wait $!
done
