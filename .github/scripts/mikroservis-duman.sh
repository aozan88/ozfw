#!/usr/bin/env bash
# Mikroservis örneğinin duman testi: docker-compose ile ayağa kalkmış iki servis + gateway + PostgreSQL + RabbitMQ.
# Tüm istekler gateway'den (tek giriş) gider.
#   - Stok, Organizasyon'daki depoyu HTTP istemcisiyle doğrular (olmayan depo -> 400, gerçek depo -> 201)
#   - fiş onayının olayı outbox -> RabbitMQ -> işleyici yoluyla stok hareketini yazar
#   - servis uçları (/_servis) dışarıdan erişilemez
set -euo pipefail

G="${GATEWAY:-http://localhost:5000}"
hata() { echo "::error::$*" >&2; exit 1; }

echo "Gateway ve servisler bekleniyor ($G) ..."
token=""
for _ in $(seq 1 90); do
  token=$(curl -sf -X POST "$G/api/dev/token" -H "Content-Type: application/json" -d '{}' | jq -r '.data.accessToken' 2>/dev/null || true)
  if [ -n "$token" ] && [ "$token" != "null" ] \
     && curl -sf -o /dev/null -H "Authorization: Bearer $token" "$G/api/stok/birimler"; then
    break
  fi
  token=""
  sleep 2
done
[ -n "$token" ] || hata "Servisler 3 dakikada hazır olmadı"
H=(-H "Authorization: Bearer $token" -H "Content-Type: application/json")

istek() {   # istek <yöntem> <yol> [gövde] -> "<durum> <gövde>"
  local yanit govde=()
  if [ -n "${3:-}" ]; then govde=(-d "$3"); fi
  yanit=$(curl -s -w '\n%{http_code}' -X "$1" "${H[@]}" "$G$2" "${govde[@]}")
  echo "$(tail -n1 <<<"$yanit") $(sed '$d' <<<"$yanit")"
}
beklenen() {   # beklenen <durum> <açıklama> <yöntem> <yol> [gövde]; gövdeyi stdout'a yazar
  local sonuc durum
  sonuc=$(istek "$3" "$4" "${5:-}")
  durum=${sonuc%% *}
  [ "$durum" = "$1" ] || hata "$2: beklenen $1, gelen $durum (${sonuc#* })"
  echo "  ok  $2 [$durum]" >&2
  echo "${sonuc#* }"
}

depo=$(beklenen 201 "depo (OrganizasyonApi)" POST /api/organizasyon/depolar '{"kod":"D1","ad":"Merkez","aktif":true}' | jq -r '.data.id')
birim=$(beklenen 201 "birim (StokApi)" POST /api/stok/birimler '{"kod":"ADET","ad":"Adet","aktif":true}' | jq -r '.data.id')
kart=$(beklenen 201 "stok kartı" POST /api/stok/stok-kartiler "{\"kod\":\"K1\",\"ad\":\"Vida\",\"birimId\":\"$birim\",\"kdvOrani\":20}" | jq -r '.data.id')

satir="[{\"stokKartiId\":\"$kart\",\"miktar\":5,\"birimId\":\"$birim\"}]"
beklenen 400 "olmayan depoya referans (HTTP istemcisiyle uzak doğrulama)" POST /api/stok/malzeme-fisleri \
  "{\"tarih\":\"2026-11-29\",\"depoId\":\"$(cat /proc/sys/kernel/random/uuid)\",\"satirlar\":$satir}" > /dev/null
fis=$(beklenen 201 "gerçek depoyla fiş" POST /api/stok/malzeme-fisleri \
  "{\"tarih\":\"2026-11-29\",\"depoId\":\"$depo\",\"satirlar\":$satir}" | jq -r '.data.id')
beklenen 200 "fiş onayı" POST "/api/stok/malzeme-fisleri/$fis/onayla" > /dev/null

adet=0
for _ in $(seq 1 30); do
  adet=$(istek GET "/api/stok/hareketler?stokKartiId=$kart" | cut -d' ' -f2- | jq '.data.totalCount')
  [ "$adet" = "1" ] && break
  sleep 1
done
[ "$adet" = "1" ] || hata "onay olayı stok hareketini yazmadı (outbox -> RabbitMQ -> işleyici)"
echo "  ok  onay olayı RabbitMQ üzerinden stok hareketini yazdı" >&2

beklenen 404 "servis uçları gateway'den kapalı" GET "/api/organizasyon/_servis/referans/Depo/$depo" > /dev/null
echo "Duman testi geçti."
