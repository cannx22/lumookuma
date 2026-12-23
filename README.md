# Lumo Okuma

Sayaç okuma ve ısınma/su faturalandırma sistemi.

> Yapım aşamasında. Coolify kurulumu, TCP port ayarı ve yedekleme adımları 7. aşamada bu dosyaya eklenecek.

## Yerel geliştirme

Gerekenler: .NET SDK 10, Node 24, PostgreSQL 16 program dosyaları (servis olarak çalışması gerekmez), Git Bash.

```bash
scripts/dev-db.sh start          # .local/ altında ayrı bir veritabanı açar (127.0.0.1:54329)

export APP_SECRET=$(openssl rand -hex 32) ADMIN_EMAIL=siz@ornek.com ADMIN_PASSWORD='Gecici-Sifre1'
dotnet run --project src/Lumo.Api   # http://127.0.0.1:5080

cd web && npm install && npm run dev   # http://localhost:5173
```

`APP_SECRET` değerini saklayın; her açılışta yenisini üretirseniz kayıtlı SMTP/SMS şifreleri okunamaz. PostgreSQL başka bir klasördeyse `PG_BIN` ile belirtin.

## Testler

```bash
scripts/dev-db.sh start
dotnet test                      # hesaplama, iş kuralları, yetki ve bayi izolasyonu (gerçek PostgreSQL)
scripts/e2e.sh                   # tarayıcı testleri: masaüstü ve telefon (Microsoft Edge)
```

Ortam değişkenleri [.env.example](.env.example) dosyasında açıklanmıştır.
