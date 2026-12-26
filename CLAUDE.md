# FNF Sayaç Okuma Sistemi

Modemlerden M-Bus sayaç okuyan, ısınma/su giderini dairelere paylaştırıp faturalandıran çok bayili sistem. Eski FNFMeterStats projesinin aynı iş mantığıyla, hataları giderilmiş yeniden yazımı.

**Eski proje yalnızca referanstır:** değiştirme, buraya kopyalama, git'e ekleme. İçindeki şifreleri kullanma veya yazdırma, uzak veritabanına bağlanma.

## Mimari
- `src/Lumo.Core`: varlıklar, iş kuralları, EF Core. Arayüzden bağımsız.
- `src/Lumo.Billing`: dönem hesabı. Veritabanı ve arayüz bilmez; `BillingEngine.Calculate(BillingInput)` girdi alır, sonuç verir. Not ve hataları kod olarak döner.
- `src/Lumo.Api`: `/api/v1` uçları, oturum, erişim kuralları; üretimde arayüzü de sunar.
- `web`: React + TypeScript + shadcn/ui (Türkçe, mobil uyumlu). Yalnızca API'yi kullanır.
- `tests/Lumo.Tests`: gerçek PostgreSQL üzerinde testler. `web/e2e`: tarayıcı testleri.
- `tools/EskiKarsilastirma`: eski ve yeni hesabı karşılaştıran araç; çözüme dahil değildir, `scripts/compare-old.sh` çalıştırır.
- `src/Lumo.Gateway`: modemlerin bağlandığı ayrı süreç (TCP 1071). Tüm durum veritabanındadır, istenen anda kapanıp açılabilir. Tabloları `Lumo.Api` günceller, servis bekler. Günlük okuma (22:00) ve temizlik de buradadır.
- `src/Lumo.Documents`: PDF (A5 fatura, 80 mm fiş, A4 liste) ve Excel. Ayrı servis gerektirmez; yazı tipi gömülüdür. PDFsharp **6.2.4'te sabittir**: 6.5+ AGPL veya ücretli lisans ister.
- `tools/ModemSimulatoru`: gerçek modem gibi davranan istemci; testler ve elle deneme için.

## Yayın
`Dockerfile` üç imaj üretir (web, gateway, backup); `docker-compose.yml` Coolify içindir, kurulum README.md'de. Tabloları yalnızca `web` günceller. Günlük yedek `scripts/backup.sh`. Geliştirme bilgisayarında Docker yok: imajlar burada derlenmedi, yalnızca aynı `dotnet publish` çıktısı uçtan uca denendi.

## Komutlar
- `scripts/dev-db.sh start|stop|status`; `scripts/test.sh [test sınıfı ...]` (sunucu testleri, gruplar aynı anda, ≈40 sn); `scripts/e2e.sh [dosya]` (tarayıcı testleri, ≈1 dk)
- Simülatör: `dotnet run --project tools/ModemSimulatoru -- 127.0.0.1 1071 yeni 12345678:kalorimetre:1520.5`
- `ESKI_PROJE=<eski proje klasörü> scripts/compare-old.sh [adet] [--altin]`: rastgele binaları iki motorda hesaplar, fark varsa hata verir (5000 bina ≈ 1 dk). Eski kodu yalnızca git dışındaki `.local/eski`'ye kopyalar. **`Lumo.Billing` değişince çalıştır.** `--altin`, `dotnet test`'in kullandığı kayıtlı sonuçları yeniler; yalnızca onaylı bir değişiklikten sonra kullan.
- Migration: `dotnet ef migrations add Ad --project src/Lumo.Core --startup-project src/Lumo.Api -o Data/Migrations`

## Değişmez kurallar
- **Bayi izolasyonu:** bayiye ait her varlık `IResellerOwned` olur; `AppDb` filtreyi ve yazma korumasını kendisi ekler. Kapsam varsayılan olarak kapalıdır. `IgnoreQueryFilters` yalnızca `AuthService`'te ve gerekçesi yorumda yazılı istisnalarda kullanılır. `ExecuteUpdate/Delete` yazma korumasından geçmez, sorgusu filtreli olmalıdır.
- Her uç nokta `.Require(yetki)`, `.AnyUser()` veya `.AllowAnonymous()` taşır; test bunu denetler.
- `UserKind` açıkça saklanır. "Bayisi yoksa yöneticidir" çıkarımı yapılmaz (eski sistemdeki açık).
- Kimse kendisinde olmayan yetkiyi veremez, kendinden yetkili kişiyi yönetemez.
- İlişkiler değişmeyen iç ID ile kurulur; IMEI, sayaç no, daire no ile asla.
- Bina, daire, sayaç silmenin tek yolu `RecordCloser`'dır; açık işleri de kapatır. Geçmiş okuma ve faturalar silinmez.
- **Okuma işleri (`ReadingJob`) kilit değil süreli kira kullanır.** Sonuç yalnızca kirayı tutan bağlantı, sayaç numarası ve modemin binası hâlâ aynıysa yazılır; değilse atılır. Modem binadan ayrılırken tek yol `ReadingQueue.ReleaseModemAsync`.
- `Meter` ve `ReadingJob` satır sürümü (xmin) taşır: yüklenip kaydedilen sayaç arada `ExecuteUpdate` ile değiştirilmemelidir.
- Modem protokolü: `CCID;IMEI;arıza;sürüm` tanışması (CCID okunmaz), `E5` canlılık, okuma komutu `sıfırla-seç-iste`. `MBus.ReadCommand` çıktısı ve değer seçme kuralı eski sistemle birebir doğrulanmıştır, değiştirme.
- Paket sınırı (`PackageService.RequireRoomAsync`) açık işlem içinde, bayi satırı kilitlenerek denetlenir. Abonelik salt-okunur kuralı `UseAccessRules` içindedir.
- Sayaç düzenleme isteği endeks değiştirmez; endeks yalnızca `/meters/{id}/index` ve okuma ile değişir.
- **Hesaplama mantığı kullanıcı onayı olmadan değişmez.** Onaylı düzeltmeler aşağıdadır.
- Dönem (`TermService`): bina satırı kilitlenir, binada tek onaysız dönem olur. Daire ve sayaç bilgisi döneme kopyalanır; sonradan değişse de fatura değişmez. Onay endeksi devreder, geri alma eski haline döndürür; dönemden sonra gelen okuma ve sayaç değişimi ikisinde de korunur.
- Dönem formu eski sihirbazın beş adımını tek sayfada yapar (`terms.tsx`, `missing.tsx`): okunamayan sayaca son endeks veya kalorimetreye paylaşım tipi (tek tek/toplu; yalnız bu dönem için, `isPersistent=false`), ek giderler, fiyatlar, gaz ve su faturası. Kışın hiç okunamamış kalorimetrenin tipi seçilmeden form gönderilmez (`NeedsSharing`). Özel oran yalnız "en düşük" seçiminde sorulur, diğerlerinde silinir.
- Dönem adı önerisi: ayın 15'inden önce geçen ay. Sitede en az ısınma payı 0 ise 70 önerilir. Son ödeme, fatura tarihinden sonra olmalıdır. Su faturası yalnız bilgidir, hesaba girmez.
- Eski üst sınırlar (gaz faturası 500.000, su faturası 100.000, gaz birim fiyatı 150, su birim fiyatı 1.000, hizmet bedeli 150) engel değil, onay sorusudur.
- Fatura satırları tek yerden (`InvoiceLines`) üretilir ve toplamları her zaman fatura toplamıdır; ekran, PDF ve fiş aynı satırları kullanır.
- Excel aktarımı (`MeterSheetService`) önce ön izlenir; hata varsa hiçbir satır işlenmez. Eski tarihli dosya yeni okumayı ezmez.
- Hesap geçişi (`/auth/resellers`, `/auth/switch-reseller`) yöneticinin kendi rolüyle denetlenir (`CurrentUser.CanSwitch`); bir bayinin kapsamında çalışmaz, yoksa o bayinin kayıtlarına başka bayinin adı yazılır.
- **Hesap başvurusu:** firma `/hesap-olustur` ile kendi hesabını açar; `Reseller.ApprovedAt` boş olduğu sürece kimse giremez, bayi listesinde, geçiş listesinde ve raporlarda görünmez. Başvuru ad çakışmasını söylemez, onayda denetlenir. Bayide il, ilçe, açık adres, yetkili, telefon ve e-posta zorunludur.
- **Bir binanın tek modemi olur** (`ModemService.ApplyAsync`, bina satırı kilitli). **Bir binaya bağlı modem başka binaya bağlanamaz** (`modem_in_use`) ve seçim listelerinde görünmez (`modems?free=true`, `hasModem`); önce "Binadan ayır" ile boşa çıkarılır. Kural öncesinden iki modemli binalar okunmaya devam eder. Yönetici (bayi hesabına geçmeden) modemi yalnız silebilir.
- Okuma, tür veya seçili sayaçlarla sınırlanabilir (`MeterSelection`). Seçilenler bekleyenlerin önüne geçer; süren bina okuması kaybolmaz.
- Okuma oranı her ekranda aynıdır: bu dönem okunmuş ve son denemesi başarısız olmayan sayaç / tüm sayaçlar.
- Bayi hesabında menüde, sekme başlığında ve belgelerde ürün adı değil bayinin adı ve logosu görünür. `Lumo.Documents` ürün adını yazmaz.
- Arayüzde "9.000" dokuz bindir (`parseNumber`).
- İzleme ve raporlar (`MonitorService`) salt okunurdur; raporlar yalnız onaylı dönemleri toplar. Bayiye sistem yöneticisinin adı gösterilmez.
- Gizli değerler git'e girmez. Eski `docs` JSON'larında isim/telefon alanları vardır; test verisi olacaksa önce anonimleştir.

## Alınan kararlar
- Sitedeki her blok bina sınırında 1 bina sayılır.
- Abonelik bitince 7 gün ek süre, sonra salt okunur: okuma durur, eski faturalar görülür.
- Dönem mantığı eski projedeki gibi: yaz, kış, devir. "Yan dönem" ayrı bir özellik değildir.
- Eski sistemdeki "protokol 1" (M-Bus) sayaçlar hiçbir zaman modemden okunmuyordu; yeni sistemde "Elle" okunan sayaçtır. Yalnızca "protokol 2" modemle okunur.
- Eski veri taşınmaz. İl/ilçe gömülüdür. Aylık bölge oranları (RegionRates) eski depoda boştu; yerine alt ısıl değer ve fiyatlar binada ve dönem ekranında elle girilir, son kullanılan değer önerilir.
- **Bayi şifresi sıfırlama** (`ResellerService.ResetPasswordAsync`, ayrı yetki `resellers.reset-password`): bayinin "Yönetici" rolündeki kullanıcısına geçici şifre verir, oturumlarını kapatır; şifre yalnız o yanıtta görünür, kayda yazılmaz.
- **Bayinin yetkili kişisi, yöneticisinin kullanıcı hesabıdır:** ad, telefon ve e-posta (giriş adresi) nereden değişirse değişsin birlikte değişir (`SyncManagerAsync`, `UserService.UpdateAsync`). E-postayı yalnız "Yönetici" rolü veya `resellers.reset-password` yetkisi değiştirebilir.
- Üst bayi alt bayinin verisini göremez; bayi ekleme, başvuru onaylama ve hesaba geçme yalnızca sistem yöneticisindedir.
- Modemi bayi kendi kaydeder, yönetici hepsini görür ve silebilir. IMEI sistem genelinde benzersiz, 15 hane + Luhn kontrollü.
- "Sayaç no düzeltme" ile "sayaç değişimi" ayrı işlemlerdir; değişimde eski ve yeni sayacın tüketimi toplanır.
- Site döneminde gaz tutarı bina başına, tek ekrandan girilir; ya tüm binaların dönemi oluşur ya hiçbiri.

### Eski hesaplama/fatura hatalarında onaylı davranış
1. Sayaca özel manipülasyon oranı yüzde olarak uygulanır (eskiden 100 kat etkiliydi: `/100` eksikti).
2. "Bina ortalaması/en düşük" seçili sayaç değerin üstünde tüketince hesaplama çökmez.
3. A5 faturada sıcak su "Şebeke" ve "Isıtma" tutarları doğru satırda.
4. Site toplu dönemi çalışır ve bölünmez (tek işlem).
5. Termal fişte tüm gider satırları doğru alanlardan gelir.
6. Gaz birim fiyatı: "Faturalanan" elle girilen fiyatı kullanır ve alanı gösterir; "Hesaplanan" fiyatı tutar/tüketimden çıkarır ve alanı gizler. Sunucu hesabı aynıdır, ters olan ekrandı.
7. Sıfıra bölme yerine anlaşılır hata.
8. KDV ve kuruş yuvarlaması eklenmez (eskisi gibi).
9. Yalnızca binanın son döneminin onayı geri alınabilir.

Bilinen ve **korunan** eski davranışlar (değiştirmek için onay gerekir):
- Seçili dairelerden sayacı olmayanın ek gider payı kimseye faturalanmaz (`UninvoicedExtraCosts`); üstlenecek daire kalmayan muafiyet dağıtılmaz (`UndistributedExemptions`). Dönem ekranı ikisini de uyarı olarak göstermeli.
- Isınma/su muafiyeti yalnızca "ortak gidere dahil" dairelerde uygulanır.
- Fatura toplamı eksiye düşerse 0 yazılır.
- Hesapta float/double/decimal karışımı ve işlem sırası eskisiyle aynıdır; sadeleştirme sonucu kaydırır.

Bu maddeler dışında eski ve yeni sonuç birebir tutmalıdır.

## Arayüz dili
Beyaz yüzey, açık gri menü, tek ana renk (kobalt). Renkler `index.css` değişkenlerinden gelir; sayfada sabit renk (`amber-100` gibi) kullanılmaz. Koyu görünüm aynı değişkenlerin `.dark` karşılığıdır; yeni renk eklenince ikisine de yazılır (seçim `lib/theme.ts`, düğme `ThemeButton`). Belgeler (PDF) her zaman beyazdır. Ortak parçalar `components/app/common.tsx` içindedir: `Status` (durum), `Facts` (özet sayılar), `MeterMark` (ısı turuncu, sıcak su gül, soğuk su mavi), `Register` (ondalık kırmızı), `More` (nadiren değişen ayarlar), `FormBar` (altta sabit kaydet). Bir ekranda tek dolu düğme olur; silme işlemleri "⋯" menüsündedir. Bina modemi binanın sayfasından seçilir (`BuildingModem`). Ctrl+K hızlı aramadır. Listelerde satırlar bir açık bir koyudur (`DataList` kendisi yapar, elle yazılan listeye `striped` sınıfı verilir). Grafikler `components/app/charts.tsx` içindedir; dolgu renkleri (`chart-ok/warn/bad`) iki görünümde de renk körlüğü denetiminden geçti, değişirse yeniden ölçülür. Bina sayfasında okunan sayaç canlı işaretlenir, sonucu gelen daire yeşil/kırmızı yanar (`useFlash`), `Takip et` ekranı sıradaki sayaca kaydırır.

## Aşamalar
- [x] 1. İskelet, giriş, bayi, kullanıcı, rol/yetki, izolasyon
- [x] 2. Hesaplama motoru ve eski/yeni karşılaştırma testleri
- [x] 3. Bina, site, daire, sayaç, bayi paketleri ve abonelik (bayi silmede bina kontrolü dahil)
- [x] 4. Modem servisi, süreli okuma işleri, simülatör (IMEI, kayıtsız IMEI, taşıma, ID değişimi, silme, yarıda kalma, yeniden başlama)
- [x] 5. Dönem, site faturalandırma, PDF, Excel
- [x] 6. Ana sayfa, canlı izleme, raporlar, olay kayıtları
- [x] 7. Docker/Coolify, TCP 1071, yedekleme, README, son güvenlik testi

Her aşama sonunda: testler geçer, bu dosya güncellenir, commit atılır. Kullanıcı 23.12.2026'da kalan aşamaların onay beklenmeden art arda yapılmasını istedi; hesaplama mantığını değiştirmek yine onay ister. Test edilemeyenler açıkça söylenir.

## Kalan işler
- Denenmedi: Docker imajları ve Coolify, gerçek modem ve sayaç, gerçek SMTP.
- Kullanıcı kararı bekleyen: korunan iki eski davranış (`UninvoicedExtraCosts`, `UndistributedExemptions`).
- Altyapısı hazır, yapılmadı: ödeme (paket değişiklik kaydına bağlanır), mobil uygulama (`Authorization: Bearer` ile aynı API), SMS gönderimi, yedeğin başka sunucuya kopyalanması.
