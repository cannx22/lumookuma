# FNF Sayaç Okuma Sistemi

Modemlerden M-Bus sayaç okuyan, ısınma ve su giderini dairelere paylaştırıp faturalandıran çok bayili sistem.

| Parça | Görevi |
|---|---|
| `web` | Arayüz ve API (8080, Coolify üzerinden HTTPS) |
| `gateway` | Modemlerin bağlandığı servis (TCP 1071, doğrudan) |
| `db` | PostgreSQL 16, kalıcı `db-data` diski |
| `backup` | Günlük yedek, kalıcı `yedekler` diski |

## Coolify ile kurulum

1. **DNS:** alan adınız için sunucunun IP adresine A kaydı açın. Modemler için de ayrı bir ad (ör. `modem.ornek.com`) açmanız önerilir; sunucu değişirse modemlere tek tek gitmezsiniz. Cloudflare kullanıyorsanız modem adresinde vekil (turuncu bulut) **kapalı** olmalıdır.
2. **Kaynak:** Coolify'da *New Resource → Git Repository* ile bu depoyu seçin. *Build Pack* (yeni sürümde *Build strategy*) **Docker Compose**, dosya `/docker-compose.yml`, dal `main`.
3. **Ortam değişkenleri:** aşağıdakileri girin. Tümü [.env.example](.env.example) içinde açıklanmıştır.

   | Değişken | Değer |
   |---|---|
   | `PUBLIC_URL` | `https://okuma.ornek.com` (sonunda `/` olmadan) |
   | `POSTGRES_PASSWORD` | `openssl rand -hex 24` çıktısı |
   | `APP_SECRET` | `openssl rand -hex 32` çıktısı. **Ayrı bir yerde saklayın**; kaybolursa kayıtlı SMTP/SMS şifreleri okunamaz |
   | `ADMIN_EMAIL`, `ADMIN_PASSWORD` | İlk yönetici. İlk girişte şifre değiştirilir, sonra bu ikisini silin |
   | `SMTP_*` | Şifre yenileme e-postaları için. Boşsa e-posta gitmez |

4. **Alan adı:** `web` servisinin *Domains* alanına `https://okuma.ornek.com:8080` yazın. Buradaki 8080 yalnızca iç porttur; site normal adresten açılır. Diğer servislere alan adı vermeyin.
5. **Modem portu:** sunucunun ve sağlayıcının (Hetzner, AWS vb.) güvenlik duvarında **TCP 1071**'i açın. Bu port HTTP değildir, Coolify vekilinden geçmez. Farklı port için `MODEM_PORT` verin. Modemler UDP kullanmaz.
6. **Yayınlayın** ve kontrol edin:
   - `https://okuma.ornek.com/health` adresi `ok` döner.
   - Başka bir bilgisayardan `Test-NetConnection modem.ornek.com -Port 1071` (Windows) veya `nc -vz modem.ornek.com 1071` bağlanır.
7. **İlk işler:** yönetici olarak girin, bayi ekleyin, paketini belirleyin. Bayi hesabında binayı ve modemi (IMEI) ekleyin. Modem bağlanınca kendiliğinden aktif olur ve okuma başlar.

Alan adını değiştirmek için `PUBLIC_URL` değerini ve Coolify'daki alan adını değiştirip yeniden yayınlayın.

### Modem ayarı

Modeme sunucu adresi ve port 1071, TCP istemci olarak girilir. Bağlanan ama kayıtlı olmayan modemlerin IMEI'leri sistem yöneticisinin **Modemler** sayfasında görünür. SIM kart veya CCID kaydı gerekmez.

### Güncelleme

`main` dalına gönderilen değişiklik yeniden yayınlanır. Veritabanı tablolarını `web` kendisi günceller, `gateway` bunu bekler. Yarıda kalan okumalar servis açılınca devam eder. Büyük güncellemeden önce elle yedek alın.

## Yedekleme

Her gün Türkiye saatiyle 03:00'ten sonra `yedekler` diskine `lumo-YYYY-AA-GG.dump` yazılır, `BACKUP_DAYS` günden (varsayılan 14) eskiler silinir.

**Bu yedekler aynı sunucudadır.** Sunucu kaybolursa onlar da kaybolur. Düzenli olarak başka bir yere kopyalayın ve `APP_SECRET` değerini yedekten ayrı saklayın. Yedeklerde kişisel veri vardır, paylaşmayın.

Aşağıdaki komutlar sunucuda çalışır. Kapsayıcı adlarını `docker ps` ile bulun.

```bash
docker exec BACKUP_KAPSAYICISI backup.sh simdi                 # hemen yedek al
docker exec BACKUP_KAPSAYICISI ls -lh /yedek                   # yedekleri listele
docker cp BACKUP_KAPSAYICISI:/yedek/lumo-2026-12-23.dump .     # dışarı al
```

**Geri yükleme** mevcut verinin yerine yedeği koyar:

```bash
docker exec BACKUP_KAPSAYICISI backup.sh simdi                 # önce bugünkü hali yedekle
docker stop WEB_KAPSAYICISI GATEWAY_KAPSAYICISI
docker exec BACKUP_KAPSAYICISI pg_restore --clean --if-exists --no-owner --single-transaction -d lumo /yedek/lumo-2026-12-23.dump
docker start WEB_KAPSAYICISI GATEWAY_KAPSAYICISI
```

Geri yüklemeyi gerçekten ihtiyaç olmadan önce bir kez deneyin.

## Sunucuda Coolify olmadan

`.env.example` dosyasını `.env` olarak kopyalayıp doldurun, `docker compose up -d --build` çalıştırın. `web` dışarı port açmaz; önüne HTTPS sağlayan bir ters vekil koyun.

## Yerel geliştirme

Gerekenler: .NET SDK 10, Node 24, PostgreSQL 16 program dosyaları (servis olarak çalışması gerekmez), Git Bash.

```bash
scripts/dev-db.sh start          # .local/ altında ayrı bir veritabanı açar (127.0.0.1:54329)

export DATABASE_URL="Host=127.0.0.1;Port=54329;Database=lumo;Username=lumo" APP_SECRET=$(openssl rand -hex 32) ADMIN_EMAIL=siz@ornek.com ADMIN_PASSWORD='Gecici-Sifre1'
dotnet run --project src/Lumo.Api          # http://127.0.0.1:5080
dotnet run --project src/Lumo.Gateway      # TCP 1071 (ayrı pencerede)
cd web && npm install && npm run dev       # http://localhost:5173

# Gerçek modem olmadan denemek için: önce IMEI'yi arayüzde binaya ekleyin
dotnet run --project tools/ModemSimulatoru -- 127.0.0.1 1071 yeni 12345678:kalorimetre:1520.5
```

`APP_SECRET` değerini saklayın; her açılışta yenisini üretirseniz kayıtlı SMTP/SMS şifreleri okunamaz. PostgreSQL başka bir klasördeyse `PG_BIN` ile belirtin.

## Testler

```bash
scripts/test.sh                  # hesaplama, iş kuralları, yetki, bayi izolasyonu, modem senaryoları
scripts/e2e.sh                   # tarayıcı testleri: masaüstü ve telefon (Microsoft Edge)
ESKI_PROJE=/yol/FNFMeterStats-main scripts/compare-old.sh   # eski ve yeni hesabın karşılaştırması
```
