# OzFW — Modelden tüm sistem üretimi ve topoloji bağımsızlığı: fizibilite

> Durum: analiz (29 Kasım 2026). İncelenen sürüm: OzFW `2dd077d`, justERP `feature/monorepo` `06efc37`.
> Bu belge [apphost-analiz.md](apphost-analiz.md)'nin devamıdır; oradaki altyapı profili ve OzFw Host tasarımı
> burada **topoloji** katmanının altına yerleşir.

## Özet

**Soru 1 — OzFW bugün modüler monolite uygun mu?** Hayır. OzFW bugün *modül başına ayrı API süreci* (mikroservis)
varsayımıyla kurulu; süreç içi birleştirme (`USBS.AppHost`) yarım ve hatalı. Modül sınırı da korunmuyor: tüm
modüllerin entity'leri ve DTO'ları ortak iki projede (`USBS.Common.Domain`, `USBS.Common.Dtos`) duruyor, modüller arası
sözleşme (Contracts) ve outbox yok, repository her işlemde ayrı `SaveChanges` çağırıyor (iş birimi yok).
justERP bu yüzden ADR-0008 (`justERP/docs/adr/0008-ozfw-degerlendirmesi.md`) ile OzFW'yi şimdilik
dışarıda bıraktı.

**Soru 2 — "Hazır domain/şemadan 3-5 komutla backend + frontend" mümkün mü?** Evet, ama iki koşulla:

1. **Model tablo listesinden domain modeline büyümeli.** Bugünkü model (entity + alan + FK) yalnızca tanım/CRUD
   ekranlarını üretebilir. ERP'nin gövdesi olan *belge* (başlık-satır, numara serisi, durum geçişleri: taslak → onaylı
   → iptal), *defter* (append-only hareket + bakiye projeksiyonu) ve *modüller arası olaylar* modelde birinci sınıf
   kavram olursa bunların iskeleti de üretilir; yalnızca iş kuralı gövdeleri elle yazılır.
2. **Modül, dağıtımdan bağımsız bir birim olmalı.** Modül kendini kaydeden bir sözleşme (`IOzFwModule`), dışarıya
   yalnızca `Contracts` projesi ve olaylarla açılan, kendi şemasına sahip bir paket olursa; tek süreçte mi
   (modüler monolit), ayrı süreçlerde mi (mikroservis) çalışacağı bir **topoloji dosyasıyla** seçilir. Kod değişmez.

**Gerçekçi otomasyon oranı (justERP ölçeğinde):** üretilen kod satırı olarak backend'in ~%55-65'i, frontend'in
~%60-70'i (liste/form/lookup/menü). Emek ve risk olarak ise işin ~%25-35'i — değerli kısım (stok/cari defteri,
maliyet, risk, kapama, negatif stok, idempotent tüketiciler) yine elle yazılır; üretici ona *yer açar*.

**Önerilen yol:** OzFW'nin modüler çekirdeğini sıfırdan tasarlamak yerine justERP'nin `BuildingBlocks`'unu
(IModule, ModuleDbContext, outbox, `ApiResponse<T>`, izin attribute'ları, `Result/Error`) OzFW'ye "modüler paket"
olarak hasat etmek; üreticiyi şablon paketlerine (pack) ayırmak; ilk pilotu justERP'nin henüz yazılmamış bir modülünde
(Kalite ya da SatinAlma) el yazımı bir modülle kıyaslayarak yapmak. Kaba tahmin: 1 geliştiriciyle **~3-4 ay**
(aşamalar §7'de). İlk aşama (.NET 10 yükseltmesi) bağımsızdır ve hemen yapılabilir.

---

## 1. Mevcut durum: neyimiz var

| Alan | Durum | Topoloji açısından değerlendirme |
|---|---|---|
| Model okuyucular (JSON/CSV/DBML/Mermaid) + normalizer + doğrulama | ✅ Sağlam, testli | Korunur; ara model genişletilir |
| PostgreSQL DDL üretimi (idempotent, FK sıralı, döngüsel FK) | ✅ | DB-first senaryoda korunur; migration seçeneği eklenmeli |
| C# katman şablonları, `*.g.cs` + `partial` + scaffold ayrımı | ✅ İyi kalıp ("generation gap") | Korunur; şablonlar pack'lere taşınır |
| EF ↔ DDL tutarlılık testi | ✅ Değerli | Korunur, her pack için çalışır |
| `ApplyQuery` filtre motoru | ✅ Güçlü | Topolojiden bağımsız; frontend liste ekranlarının sözleşmesi olur |
| `BaseService` / `GenericRepository` / `BaseController` | ✅ CRUD için | Repository'de iş birimi yok; belge/defter için yetersiz |
| Event bus (in-memory / RabbitMQ / Kafka sahte) | ⚠ | **Outbox yok** → DB yazımı ile olay yayını atomik değil |
| AppHost | ⚠ Süreç içi birleştirici, hatalı (Swagger çakışması, tek modülün middleware'i) | Topoloji tasarımıyla yeniden yazılacak |
| Güvenlik, ayarlar, numara serisi, çok kiracılık | ❌ | justERP'de var (Identity/Settings) |
| Frontend üretimi | ❌ Bu repoda yok | Sıfırdan (README'de "başka projede kullanıldı" deniyor; o kod bu makinede bulunamadı) |

### Modüler monolite engel olan somut noktalar

| # | Sorun | Yer | Neden engel |
|---|---|---|---|
| E1 | Tüm modüllerin entity'leri tek projede | `USBS.Common.Domain/<M>Entities`, generator `entity.sbn` yolu | Modül A, modül B'nin entity'sine derleyici engeli olmadan erişir; modül ayrı servise çıkarılamaz |
| E2 | DTO'lar tek projede | `USBS.Common.Dtos/<M>Dtos` | Aynı; ayrıca "dışa açık sözleşme" ile "iç DTO" ayrımı yok |
| E3 | Modül başına `Program.cs` / `WebApplication` | `program_stub.sbn`, `api_project_stub.sbn` | Modül "uygulama" olarak üretiliyor, "kütüphane" olarak değil |
| E4 | Repository her çağrıda `SaveChanges` | `GenericRepository.AddAsync/UpdateAsync/...` | Belge + satır + outbox mesajı tek transaction'da yazılamaz |
| E5 | Outbox yok | `OzFw.EventManagement` | Monolitte de mikroserviste de güvenilir olay iletimi yok |
| E6 | Modüller aynı `DefaultConnection` | appsettings, `data_registration.sbn` | Modülü ayrı DB'ye taşıma yolu yok |
| E7 | Modüller arası FK serbest | DDL üreticisi | Şemalar arası FK, modülü ayırmayı imkânsız kılar |
| E8 | Modül başına route öneki / OpenAPI dokümanı yok | `[Route("api/[controller]")]` | Tek süreçte iki modülde aynı entity adı çakışır |
| E9 | Sabit konvansiyonlar | `BaseEntityFields` (Türkçe denetim kolonları), `timestamp` + legacy switch, `UseNpgsql`, `Projects/backend/<NS>` yolu | Başka bir projenin (justERP: `created_at`, `timestamptz`, `is_deleted`) kurallarına uyulamaz |

---

## 2. .NET ve paket güncellemesi (Aşama 0)

.NET 9 STS'nin desteği 10 Kasım 2026'da bitti (STS desteği 24 aya uzatıldıktan sonraki tarih). Hedef **`net10.0`
(LTS, Kasım 2028'e kadar)** — justERP ile aynı. .NET 11 STS olduğu için framework hedefi olmamalı.

| Konu | Bugün | Hedef |
|---|---|---|
| TargetFramework | 47 csproj'da tek tek `net9.0` | `Directory.Build.props`'ta tek satır `net10.0`, C# 14, `Nullable`, `TreatWarningsAsErrors` (kademeli) |
| Paket sürümleri | csproj'lara dağınık | `Directory.Packages.props` (merkezi paket yönetimi); justERP'nin sürümleriyle hizalı |
| SDK | sabit değil | `global.json` (`10.0.100`, `latestFeature`) |
| Solution | `USBS.sln` (43 proje) | `.slnx` + senaryo başına `.slnf` |
| `Microsoft.AspNetCore.Http(.Abstractions)` 2.3.x | eski netstandard paketleri | Kaldır → `<FrameworkReference Include="Microsoft.AspNetCore.App" />` |
| `Microsoft.EntityFrameworkCore*`, `Microsoft.Extensions.*` 9.0.x | | 10.0.x |
| Npgsql | legacy timestamp switch | `timestamptz` + UTC (switch kaldırılır; DDL üreticisi `timestamptz` yazar) — konvansiyon profiline bağlanır |
| Swashbuckle (+ Filters) | | `Microsoft.AspNetCore.OpenApi` + Scalar (modül başına doküman) |
| `Serilog.Sinks.Elasticsearch` | bakımı bırakılmış | `Elastic.Serilog.Sinks` ya da OTLP üzerinden |
| `Serilog.AspNetCore` 9 | | 10 |
| FluentValidation 11.12 | | 12.x (justERP 12.2) |
| `Newtonsoft.Json` | | `System.Text.Json` (yalnızca zorunlu yerde kalır) |
| Scriban 7.5, Mapster 7.4, RabbitMQ.Client 7.2, `System.Linq.Dynamic.Core` 1.7.4 | | Sürüm kontrolü; Mapster yerine derleme zamanlı **Mapperly** değerlendirilebilir (üretilen kodla iyi uyuşur, yansıma yok) |
| Test | xunit / Moq | xUnit v3 + Microsoft.Testing.Platform; Moq yerine NSubstitute/Shouldly (justERP ile ortak) |

Tahmin: 2-4 gün (derleme kırıkları çoğunlukla Swashbuckle ve eski HTTP paketlerinden gelir). Generator'ın
ürettiği csproj şablonları da `net10.0` ve merkezi paket yönetimine göre güncellenir.

**Uygulandı (`feature/net10-upgrade`, 29 Kasım 2026):** `net10.0`, `global.json`, `Directory.Build.props`,
`Directory.Packages.props`; eski HTTP paketleri → `FrameworkReference`; Swashbuckle → `AddOzFwOpenApi` /
`MapOzFwApiReference` (OzFw.ApiBase, yerleşik OpenAPI + Scalar); `Elastic.Serilog.Sinks` (data stream
`logs-cyslogs-default`); FluentValidation 12 (kullanılmayan `FluentValidation.AspNetCore` yerine
`DependencyInjectionExtensions`); Mapster 10; xUnit v3 + Microsoft.Testing.Platform; kullanılmayan
Aspire.Hosting.Testing ve MessagePack sabitlemesi kaldırıldı; generator csproj şablonları güncellendi. 51/51 test geçiyor.
Bilinçli olarak **ertelenenler:** `timestamptz`'ye geçiş (DB davranış değişikliği; konvansiyon profiliyle, Aşama 1-2),
`.slnx` (generator'ın `SolutionFile` sln düzenleyicisi yeniden yazılmalı), `Newtonsoft.Json` kaldırma, Mapperly,
mevcut nullable uyarılarının temizliği, derlenmeyen ve sln dışı `OzFwSeriLog` projesi.

---

## 3. Hedef: topoloji bağımsız modül

Temel fikir: **modül bir kütüphanedir, host bir dağıtım kararıdır.** Klasik monolit, modüler monolit ve mikroservis
aynı modül kodunun farklı paketlenmesidir.

```
                      ozfw.topology.json  (hangi host hangi modülleri taşır)
                              │
       ┌──────────────────────┼─────────────────────────┐
       ▼                      ▼                         ▼
  [modular-monolith]     [hibrit]                 [microservices]
  Host: Api              Host: Api (çekirdek+iş)  Host: Identity, Stok, Cari, ...
   └ tüm modüller        Host: Uretim (ayrı)       + Gateway (YARP)
       │                      │                         │
       └──── her modül: IOzFwModule + Contracts + kendi şeması + outbox ────┘
                  Contracts çağrısı: süreç içi  |  HTTP/gRPC istemcisi (otomatik seçilir)
                  Olay taşıma:       in-memory   |  RabbitMQ / Kafka          (outbox aynı)
```

### 3.1 Modül sözleşmesi

justERP'deki `IModule` genişletilerek framework'e alınır:

```csharp
public interface IOzFwModule
{
    string Name { get; }            // "Stok"
    string Schema { get; }          // "stok"
    bool IsCore { get; }            // kapatılamaz (Identity, Settings, Organizasyon)
    IReadOnlyList<string> DependsOn { get; }        // Contracts bağımlılıkları (topoloji doğrulaması için)
    void Register(IServiceCollection services, IConfiguration config);
    void MapEndpoints(IEndpointRouteBuilder app);   // /api/<modul>/... öneki modülün kendisinde
    Task InitializeAsync(IServiceProvider sp, CancellationToken ct); // migration + seed
}
```

Host'un tek işi: topolojide adı geçen modülleri bulmak, ortak altyapıyı **bir kez** kaydetmek (auth, OpenAPI,
OTel, hata yönetimi, outbox işleyici), sonra her modülün `Register` / `MapEndpoints` / `InitializeAsync`'ini çağırmak.
Generator topolojiden host başına `Modules.g.cs` üretir (yansıma ile tarama yok — justERP'deki okunabilirlik kararı).

### 3.2 Proje düzeni (modül başına 2 proje)

```
Modules/<M>/
  <NS>.Modules.<M>             iç: Domain/ Application/ Infrastructure/ Api/ (klasör; kurallar mimari testle)
  <NS>.Modules.<M>.Contracts   dış: sorgu arayüzleri, entegrasyon olayları, dış DTO'lar, izin ve ayar sabitleri
  <NS>.Modules.<M>.Client      (yalnızca mikroservis topolojisinde) Contracts'ın HTTP istemci uygulaması — üretilir
```

Bu, justERP'nin ADR-0002'siyle aynı ve OzFW'nin bugünkü 3 proje + 2 ortak proje düzeninden hem daha az proje hem
de gerçek sınır verir. Mevcut USBS düzeni "klasik/mikroservis pack"i olarak yaşamaya devam edebilir.

### 3.3 Modüller arası iletişim

| Tür | Monolit | Mikroservis | Üretici ne yapar |
|---|---|---|---|
| Senkron okuma | `IStokApi` → DI'dan iç uygulama | `IStokApi` → `Stok.Client` (HTTP, resilience, service discovery) | Arayüz, iç uygulama iskeleti, HTTP istemcisi ve karşı uç controller'ı modeldeki `queries` bölümünden üretilir |
| Yazma etkisi | Outbox → in-memory dağıtıcı | Outbox → RabbitMQ/Kafka | Olay sınıfı, yayınlama noktası (domain metodu içinde `Raise`), tüketici iskeleti + idempotency anahtarı üretilir |
| Çapraz referans | ID + Contracts sorgusuyla doğrulama | aynı | Model doğrulaması: modüller arası ilişki **FK üretmez**, `ref` → ID alanı + doğrulama kancası olur (E7) |
| Uzun iş akışı (sipariş → irsaliye → fatura) | olay zinciri | olay zinciri (+ gerekirse saga) | İlk sürümde yalnızca olay zinciri; saga ileride |

Kural (mimari testle zorlanır, generator'ın ürettiği test projesinde hazır gelir): başka modülün iç projesine,
DbContext'ine, tablosuna erişim yok; modüller arası yazma yalnızca olayla.

### 3.4 Veri

- Modül başına şema ve DbContext; bağlantı `ConnectionStrings:<Modul>` → yoksa `ConnectionStrings:Default`.
  Tek DB ile başlanır, modül ayrılınca yalnızca yapılandırma değişir (E6).
- İş birimi: repository `SaveChanges` çağırmaz; `IUnitOfWork` (DbContext) komut sonunda bir kez kaydeder;
  outbox mesajı aynı transaction'a yazılır (E4, E5). `GenericRepository` tanım tabloları için kalır ama kaydetmeyi
  bırakır.
- Şema yönetimi iki seçenek, profilden seçilir: **DB-first** (bugünkü DDL; şema zaten varsa) ya da **code-first**
  (generator EF yapılandırmasını üretir, `dotnet ef migrations add` çalıştırır). justERP code-first.
- Konvansiyon profili (E9): denetim kolonları, soft-delete biçimi (`durum=-1` / `is_deleted`), ID üretimi
  (`Guid.CreateVersion7()`), zaman tipi, iyimser kilit (`xmin`), isimlendirme (snake_case), para/miktar hassasiyeti.

### 3.5 API ve host

- Route: `/api/<modul>/<kaynak>` (kebab-case). İki stil pack'ten seçilir: OzFW'nin `POST .../getAll` zarfı ya da
  REST + `ApiResponse<T>` (justERP). `ApplyQuery` filtre gövdesi her iki stilde de `POST .../sorgula` ucuyla sunulabilir.
- Modül başına OpenAPI dokümanı (`/openapi/<modul>.json`) — frontend üretiminin girdisi.
- Mikroserviste tek frontend adresi için **YARP gateway** host'u topolojiden üretilir (route → servis eşlemesi).
- Auth her topolojide aynı JWT; izinler modülün Contracts'ındaki sabitlerden, `[HasPermission]` üretilir.

### 3.6 Neyi desteklemeye değmez

"Sınırsız klasik monolit" (tek DbContext, modüller birbirinin tablosuna erişiyor) ayrı bir hedef olarak
desteklenmemeli: modüler monolitin tek host'ta çalışması zaten "monolit" dağıtımıdır; sınırları gevşetmek ise
justERP'nin v0'da yaşadığı sorunu geri getirir. Topoloji seçenekleri: `modular-monolith` (varsayılan), `hybrid`,
`microservices`.

---

## 4. Model: tablo listesinden domain modeline

Bugünkü ara model korunur, üstüne **kind** ve davranış meta verisi eklenir. Dosya düzeni:

```
model/
  ozfw.solution.yaml        çözüm adı, namespace, pack'ler, konvansiyon profili
  ozfw.topology.yaml        host'lar ve modüller
  modules/stok.yaml         modül başına (ya da stok.dbml + stok.yaml ek meta veri)
```

```yaml
module: Stok
schema: stok
dependsOn: [Organizasyon, Settings]
permissions: [kart.okuma, kart.yazma, fis.onay]

aggregates:
  - name: Birim
    kind: tanim                 # tam CRUD + liste/form ekranı üretilir
    fields: { kod: string(20)!, ad: string(100)! }
    unique: [kod]
    ui: { display: ad, list: [kod, ad] }

  - name: MalzemeFisi
    kind: belge                 # başlık + satır, numara serisi, durum makinesi
    numbering: { series: MF, scope: sube }
    fields:
      tarih: date!
      depoId: ref(Organizasyon.Depo)!     # modüller arası → FK değil, Contracts doğrulaması
      aciklama: string(500)
    lines:
      name: MalzemeFisiSatiri
      fields: { stokKartiId: ref(StokKarti)!, miktar: decimal(18,4)!, birimId: ref(Birim)! }
    states: [Taslak, Onayli, Iptal]
    commands:
      - onayla: { from: Taslak, to: Onayli, permission: fis.onay, raises: MalzemeFisiOnaylandi }
      - iptal:  { from: Onayli, to: Iptal,  raises: MalzemeFisiIptalEdildi }

  - name: StokHareket
    kind: defter                # append-only; güncelleme/silme ucu üretilmez, ters kayıtla düzeltme
    projections: [StokBakiye(stokKartiId, depoId)]

events:
  consumes:
    - Irsaliye.IrsaliyeOnaylandi: { handler: IrsaliyeHareketYaz, idempotencyKey: [kaynakBelgeId, kaynakSatirId] }

queries:                        # Contracts'a çıkan salt okuma uçları
  - stokBakiyesi(stokKartiId, depoId) -> decimal
```

| Kind | Üretilen | Elle yazılan |
|---|---|---|
| `tanim` | Entity, EF config, DTO, doğrulama (zorunlu/uzunluk/unique), CRUD servis + uç, izinler, liste + form + lookup ekranı | Genelde hiçbir şey |
| `belge` | Aggregate kökü + satır koleksiyonu (davranışlı: `SatirEkle`, `Onayla()`), durum makinesi koruması, numara serisi çağrısı, komut uçları (`/onayla`), olay yayını (outbox), belge ekranı (başlık + satır grid, durum rozeti, komut butonları) | Onay öncesi iş kuralları (`partial void OnaylaKurallari()`), hesaplamalar (tutar, KDV), özel ekran parçaları |
| `defter` | Append-only entity, yalnızca ekleme servisi, ters kayıt yardımcısı, projeksiyon tablosu + güncelleme iskeleti, sorgu uçları, salt okunur liste ekranı | Bakiye/maliyet hesabı, kapama mantığı |
| `events.consumes` | Tüketici sınıfı, idempotency kontrolü, kayıt | Tüketici gövdesi |
| `queries` | Contracts arayüzü, iç uygulama iskeleti, HTTP istemcisi | Sorgu gövdesi (basit olanlar `select` ifadesinden üretilebilir) |

Bu, ADR-0008'deki "anemik entity / Mapster ile doğrudan kopyalama" itirazını karşılar: `belge` ve `defter` için
üretilen kod davranışlı aggregate'tir; DTO → entity kopyalama yalnızca `tanim` için kullanılır.

### Girdi kaynakları

"Domain DB şeması gibi hazır" senaryosu için yeni okuyucu en çok getiriyi verir:

- **`--from-db <bağlantı>`**: PostgreSQL `information_schema` / `pg_catalog`'dan tablo, kolon, FK, unique, comment
  okur; şemayı modüle eşler (şema adı = modül). `kind` tahmini yapar (satır tablosu `<x>_satir` + FK → `belge`;
  güncellenmeyen tarihli hareket tablosu → `defter`; diğerleri `tanim`) ve **taslak YAML** yazar. İnsan bu taslağa
  `states`, `commands`, `events` ekler — bu bilgi hiçbir şemada yoktur, otomatik çıkarılamaz.
- Mevcut DBML/Mermaid/CSV okuyucular aynı taslağı üretir.
- MSSQL/MySQL okuyucusu sonra (DDL lehçesiyle birlikte).

---

## 5. Frontend üretimi

Hedef pack: justERP frontend yığını — React 18, Vite, TypeScript, TanStack Router (dosya tabanlı) + Query, PrimeReact,
formik, i18next. (Pack yaklaşımı sayesinde ileride başka yığın eklenebilir.)

| Katman | Kaynak | Üretilen |
|---|---|---|
| Tipler + API istemcisi | Modül OpenAPI dokümanı | TS tipleri, axios istemcisi, React Query hook'ları (`useBirimList`, `useMalzemeFisiOnayla`). Hazır araç (orval / openapi-typescript) ya da kendi şablonumuz; hazır araç tercih edilir |
| Doğrulama | Model | Form şeması (yup/zod) — backend kurallarıyla aynı kaynaktan |
| Liste ekranı | Model `ui.list` + `ApplyQuery` | PrimeReact DataTable, sunucu taraflı sayfalama/sıralama, kolon filtresi → filtre ağacı dönüşümü |
| Form ekranı | Model alanları | Alan tipine göre bileşen (metin, sayı, tarih, lookup = `ref` alanları için AutoComplete), izin bazlı salt okunur |
| Belge ekranı | `kind: belge` | Başlık formu + satır grid'i, durum rozeti, `commands` butonları, onay diyaloğu |
| Route + menü | Modül listesi | `routes/<modul>/<kaynak>/...`, menü girdisi, `/api/settings/moduller`'e göre gizleme |
| i18n | Alan `description` | `tr.json` anahtarları |

Özelleştirme kalıbı backend'deki gibi: `*.gen.tsx` her üretimde yenilenir; sayfa bileşeni `slot` / prop ile
genişletilebilir (`<BirimListPage columns={...} toolbarExtra={...}/>`); elle yazılan `index.tsx` üretilmiş bileşeni
sarar ve korunur. Tamamen özel ekranlar (stok kartı detayı, cari ekstre) üreticinin dışında kalır.

---

## 6. CLI: hedef komut seti

OzFW `dotnet tool` olarak paketlenir (`dotnet tool install ozfw`); framework kütüphaneleri iç NuGet feed'inden gelir
(apphost-analiz §4.9). Hedef akış 5 komut:

```bash
ozfw new JustERP --topology modular-monolith --pack modular-rest --fe react-prime   # çözüm, BuildingBlocks referansı, host, CI
ozfw import --from-db "Host=...;Database=erp" --out model/                          # şema → taslak YAML (modül = şema)
ozfw gen                                    # tüm modüller: backend + frontend + migration/DDL + testler (idempotent)
ozfw gen --module Stok --only backend       # tek modül / tek hedef
ozfw check                                  # model doğrulama, sapma (elle düzenlenmiş .g dosyası), mimari kurallar, topoloji bağımlılıkları
ozfw up | ozfw publish compose|k8s          # topolojiye göre çalıştırma / dağıtım çıktısı (apphost-analiz C aşaması)
```

Artımlı iş için `ozfw add entity|command|event` gibi yardımcılar modele satır ekler; üretimi yine `gen` yapar
(tek doğruluk kaynağı model dosyası).

Generator iç yapısı için gerekenler:

- **Pack sistemi:** `packs/<ad>/pack.yaml` (hedef yollar, dosya → şablon eşlemesi, scaffold/generated ayrımı) +
  şablonlar. Bugünkü sabit liste (`CSharpLayerGenerator.Generate`) pack tanımından okunur. İlk pack'ler:
  `classic-usbs` (bugünkü çıktı, geriye uyum), `modular-rest` (justERP), `react-prime`.
- **Sapma takibi:** yalnızca `<auto-generated>` başlığına bakmak yerine `.ozfw/manifest.json` (dosya → içerik hash'i);
  elle değiştirilmiş üretim dosyası kesin tespit edilir, `check` CI'da çalışır.
- **Sln/slnx düzenleme**, `Directory.Packages.props`'a paket ekleme, topolojiden `Modules.g.cs` / gateway route'ları.
- **Model sürümü** ve şema (`codegen-model.schema.json` → YAML için JSON Schema; editörde otomatik tamamlama).

---

## 7. Aşamalar ve tahmin

Tahminler 1 geliştirici, tam zaman, kaba (±%40). Paralel justERP geliştirmesi sürerken takvim uzar.

| # | Aşama | İçerik | Süre | Bağımlılık |
|---|---|---|---|---|
| 0 | **.NET 10 + paket hijyeni** | §2 tablosu; testler yeşil | 2-4 gün | — |
| 1 | **Modüler çekirdek** | justERP BuildingBlocks'tan hasat: `IOzFwModule`, ModuleDbContext, iş birimi, outbox (+ in-memory/RabbitMQ dağıtıcı), `ApiResponse`/`Result`, izin altyapısı, konvansiyon profili; mimari test tabanı | 2-3 hafta | 0 |
| 2 | **Generator v2 (backend)** | Pack sistemi, genişletilmiş model (`kind`, lines, states, commands, events, queries, unique, ui), YAML okuyucu, modüller arası `ref` kuralı, migration seçeneği, manifest; `classic-usbs` ve `modular-rest` pack'leri | 3-5 hafta | 1 |
| 3 | **`--from-db` okuyucu** | PostgreSQL katalog okuma, kind tahmini, taslak YAML | 1 hafta | 2 (model) |
| 4 | **Frontend pack** | OpenAPI → istemci/hook, liste/form/belge/lookup sayfaları, route/menü, i18n | 3-4 hafta | 2 |
| 5 | **Topoloji** | `ozfw.topology`, host üretimi, Contracts HTTP istemcisi, YARP gateway, RabbitMQ/Kafka taşıma, compose çıktısı (apphost-analiz C aşamasıyla birleşir) | 2-3 hafta | 1, 2 |
| 6 | **Pilot + paketleme** | justERP'de bir modül (Kalite/SatinAlma) üretimle; el yazımıyla kıyas; `dotnet tool` + NuGet | 1-2 hafta | 2, 4 |

**Aşama 1 uygulandı (`feature/modular-core`, 29 Kasım 2026):** `Frameworks/OzFw/OzFw.Modular/` altında
`OzFw.Modular.Abstractions` (bağımlılıksız; Contracts'ların tek OzFW referansı), `OzFw.Modular`, `OzFw.Modular.Testing`
ve 30 testlik `OzFw.Modular.Tests` (TestServer'da gerçek host, EF InMemory ile outbox/inbox). justERP'ye göre eklenenler:
topoloji doğrulaması (yinelenen ad/şema/assembly, eksik ve döngüsel bağımlılık) ve bağımlılık sıralı başlatma;
`RoutePrefix` ile modül route öneki (E8) ve minimal uçlar için `MapEndpoints`; modül başına OpenAPI dokümanı;
modül başına bağlantı dizesi (E6); takılabilir `IOutboxDispatcher` ve `OutboxOptions`; sağlayıcı/konvansiyon seçenekleri
(`ModuleDbContextOptions`: snake_case, migration tablosu, sağlayıcı); `IUnitOfWork` (E4'ün çekirdek tarafı); şube
başlığı yapılandırılabilir (`Security:BranchHeader`). ERP'ye özgü `TicariBelge`/`TicariHesap`/`GenelDurum` justERP'de kaldı.
**Kalanlar:** RabbitMQ/Kafka `IOutboxDispatcher` uygulaması ve broker tarafı tüketici (Aşama 5 ile), çoklu örnek için
`SKIP LOCKED`, `timestamptz` + denetim kolonu adlarını kapsayan tam konvansiyon profili ve `GenericRepository`'nin kaydetmeyi
bırakması (generator pack'leriyle, Aşama 2), justERP'nin bu pakete geçmesi (takım kararı).

**Aşama 2a uygulandı (`feature/generator-v2`, 29 Kasım 2026):** generator pack sistemine geçti (`Packs/<ad>/pack.yaml`:
değişkenler, çıktı listesi, `scope`/`kinds`/`when`/`scaffold`, sln hedefi ve paket kuralları). Bugünkü çıktı `classic-usbs`
paketi oldu — Ornek modülü bayt bayt aynı üretiliyor. Yeni `modular-rest` paketi OzFw.Modular modülü üretir (iç proje +
Contracts + mimari test projesi; REST + `ApiResponse<T>`, izinler, iş birimi + outbox, code-first). Model genişledi:
`kind` (tanim/belge/defter), `lines`, `states`, `commands` (from/to/permission/raises), `unique`, `ui`, `route`,
`permissions`, `dependsOn`, alan `ref` — modüller arası `ref` FK üretmez, `ExternalReferences` ile doğrulanır (E7).
YAML okuyucu (satır numaralı, bilinmeyen anahtarı reddeden), `.ozfw/manifest.json` (içerik özetiyle elle değişiklik tespiti)
ve `--check` (CI, çıkış kodu 3). OzFw.Modular'a `IModuleDatabaseProvider` (host düzeyinde sağlayıcı; testlerde InMemory),
ilişkisel olmayan sağlayıcıda migration atlama ve `IExternalReferenceValidator` eklendi. Örnek: `samples/modular/stok.yaml`
→ `Projects/backend/USBS/Modules/Stok` (4 aggregate: 2 tanım, 1 belge, 1 defter; ~1.500 satır üretilmiş kod) ve elle yazılmış
7 uçtan uca test (TestServer + InMemory: CRUD, tekillik, ref doğrulaması, durum makinesi, outbox → tüketici, izinler, OpenAPI).
GenericRepository'nin kaydetmeyi bırakması (E4) classic-usbs'de değişmedi; modular-rest repository kullanmaz, DbContext iş
birimidir. **Aşama 2'nin kalanı (2b):** numara serisi, defter projeksiyonları ve ters kayıt, `events.consumes` tüketici
iskeleti, Contracts `queries`, `xmin` eşzamanlılık, migration alma (design-time factory), `ApplyQuery` filtre ucu, tam
konvansiyon profili (`timestamptz`, denetim kolonu adları).

**Aşama 2b uygulandı (`feature/generator-v2b`, 29 Kasım 2026):** belge `numbering` (OzFw.Modular'da `number_series` +
`NextNumberAsync`, sayaç belgeyle aynı transaction'da), defter ters kaydı (`POST {id}/ters-kayit`, `TersKaydiId`) ve
`projections` (her eklemede aynı iş biriminde güncellenen özet tablo + salt okunur uç), `events.consumes` (inbox ile
idempotent işleyici; gövde elle, değişiklikler inbox kaydıyla tek `SaveChanges`), Contracts `queries` (`I<M>Sorgulari`),
modül başına üretilen `ReferenceValidator` (modüller arası `ref` artık gerçekten doğrulanıyor), `Dependencies.g.props`
(dependsOn → Contracts referansı), design-time factory (`dotnet ef migrations add`), PostgreSQL'de tüm satırlarda `xmin`
iyimser kilit. İkinci örnek modül `samples/modular/organizasyon.yaml`; Stok testleri gerçek Organizasyon modülüyle çalışıyor
(fiş onayı → outbox → işleyici → hareket + bakiye; iptal → ters kayıt; aynı olay iki kez işlenmiyor). modular-rest'in
konvansiyonları justERP'yle aynı (`timestamptz`, `created_at`, `is_deleted`); classic-usbs için profil eklenmedi.
**Ertelenenler:** `ApplyQuery` filtre ucu (Aşama 4'te liste ekranlarıyla birlikte), istemciden gelen sürümle iyimser kilit,
numara serisinde şube kapsamı, classic-usbs konvansiyon profili. Sıradaki: Aşama 3 (`--from-db`) ya da Aşama 4 (frontend pack).

**Aşama 3 uygulandı (`feature/from-db`, 29 Kasım 2026):** `import --from-db <bağlantı | env:AD>` PostgreSQL kataloğunu
(`pg_catalog`: tablo, kolon, PK, FK + `ON DELETE`, tekil kısıt/index + kısmi koşul, açıklamalar) okur ve şema başına taslak
YAML yazar; kod üretmez, var olan taslağın üzerine `--force` olmadan yazmaz. Kind tahmini §4'teki gibi (satır tablosu →
`belge` + `lines`, `numara` → `numbering`, `ters_kaydi_id` ya da hareket adı + tarih → `defter`) ve ek olarak defterin alt
kümesi olan tablo → `projections`. Taban kolonları hedef pakete göre atlanır; FK'sız `x_id` kolonu başka şemadaki tek `x`
tablosuyla eşleşirse modüller arası `ref` tahmin edilir (OzFW modüller arası FK üretmediği için kendi şemasını geri
okuyabilmek bunu gerektirir). Şemayı değiştirebilecek her nokta (`id` olmayan PK, desteklenmeyen tip, enum, modüller arası
FK, ifadeli index ...) taslakta `# UYARI:` olarak yazılır; taslak okuyucu ve paket kurallarıyla doğrulanır. Gerçek
PostgreSQL testi (`OZFW_TEST_POSTGRES` varsa): Organizasyon + Stok'un EF şeması kurulup geri okununca `stok.yaml` ile alan
alan aynı model çıkıyor (durumlar/komutlar/izinler hariç; bunlar şemada yok). **Ertelenenler:** MSSQL/MySQL okuyucusu,
`description`'ların üretilen EF eşlemesine yazılması (`HasComment`; şu an açıklamalar şemaya gitmediği için OzFW'nin
kendi şemasından geri okunamıyor), var olan taslağa birleştirme (şimdilik üzerine yazma ya da atlama). Sıradaki: Aşama 4
(frontend pack).

**Aşama 4a uygulandı (`feature/frontend-pack`, 29 Kasım 2026):** `react-prime` ön yüz paketi (`target: frontend`,
`requires: [modular-rest]`); modelde `frontend: react-prime` ile aynı komut backend'le birlikte üretir. §5'teki yığın
justERP'nin gerçek yığınına göre güncellendi: React 19, Vite 8, TanStack Router + Query, PrimeReact 10; formik ve i18next
kullanılmıyor. **§5'ten sapma:** tipler ve API istemcisi OpenAPI'den (hazır araç) değil aynı modelden üretilir. Çalışan
backend gerekmez, üretim deterministik kalır ve DTO'lar backend record'larıyla aynı kaynaktan gelir. Ekranların davranışı
test edilebilir bir çalışma zamanında (`src/ozfw/*.gen`: `TanimSayfasi`, `BelgeSayfasi`, `DefterSayfasi`,
`ProjeksiyonSayfasi`); üretilen sayfalar bildirimseldir (alan tanımları + API bağlantısı). Route dosyaları bir kez üretilir ve
özelleştirme yeridir (§5'teki kalıp). Menü modüllerden derleme anında toplanır. i18n yerine modelde `ui.title`, `ui.item`,
`ui.labels` (alan/durum/komut) var; verilmeyen etiket addan türetilir. Örnek: `Projects/frontend/USBS` (Organizasyon + Stok);
`npm run build` (vite + tsc) ve 16 vitest testi geçiyor (çalışma zamanı birim testleri + her sayfanın duman testi).
Paketler yerel npm önbelleğinden çevrimdışı kuruldu. **Ertelenenler:** liste filtresi / arama (backend `ApplyQuery`
ucuyla birlikte), giriş sayfası ve kimlik bağlantısı (şimdilik `ayarlar.ts`), ayrıntılı özelleştirme yuvaları, e2e
testleri (çalışan modüler host Aşama 5'te).

**Aşama 5a uygulandı (`feature/topology`, 29 Kasım 2026):** `ozfw.topology.yaml` (modeller + host → modüller) ve
`--topology`: tek komut tüm modülleri (backend + ön yüz) ve host projelerini üretir (`modular-host` paketi;
`Modules.g.cs` + `Modules.g.props` topolojiden, `Program.cs` / ayarlar bir kez). Doğrulama: modül tek host'ta, portlar ve
adlar tekil, bağımlı modüller aynı host'ta. OzFw.Modular'a geliştirme desteği eklendi: `AddOzFwDevelopmentIdentity` +
`POST /api/dev/token` (yalnızca Development) ve `Database:CreateTablesWithoutMigrations` (migration'ı olmayan modülün boş
şemasını modelden kurar). **Uçtan uca doğrulandı:** üretilen `USBS.Hosts.Api` gerçek PostgreSQL 17'de (Docker) açıldı,
tablolar bağımlılık sırasıyla kuruldu; üretilen ön yüzden depo/birim/stok kartı, satırlı malzeme fişi (`MF2026000001`)
oluşturuldu ve onaylandı → outbox → Stok işleyicisi → stok hareketi + bakiye (150); ters kayıt 201, ikinci deneme 409,
bakiye 0. Bu, aynı modelden üretilen backend + ön yüz + host'un birlikte çalıştığı ilk doğrulama. **Kapsam kararı:**
mikroservis kısmı (Contracts HTTP istemcisi, broker dağıtıcısı, YARP gateway, compose — Aşama 5b) ihtiyaç kanıtlanana kadar
ertelendi (§8'deki "mikroservis bedava sanılması" riski); sıradaki Aşama 6 (justERP pilotu + `dotnet tool` paketleme).

**Aşama 6a (paketleme) uygulandı (`feature/ozfw-tool`, 29 Kasım 2026):** üretici `OzFw.Tool` (`dotnet tool`, komut
`ozfw`): `init`, `gen`, `check`, `import`, `--version`; `gen`/`check` topolojiyi kökte ya da `model/` altında kendisi
bulur. `OzFw.Modular.Abstractions`, `OzFw.Modular`, `OzFw.Modular.Testing` NuGet paketi (ortak `OzFwVersion` 0.6.0).
Üretilen projeler OzFW'ye repo içinde göreli proje referansıyla, dışında paket referansıyla bağlanır (`--framework auto`);
paket sürümleri merkezi paket yönetiminden, eksikleri `gen` bildirir. `ozfw init` yeni çözümün `global.json`,
`Directory.Build.props`, `Directory.Packages.props` (aracın derlendiği sürümlerle), sln, topoloji ve örnek modelini yazar.
**Repo dışında doğrulandı:** paketler yerel bir klasöre üretildi, araç oraya kuruldu; boş bir klasörde `ozfw init` → `ozfw gen`
→ `dotnet build` (0 hata, 0 uyarı) → `dotnet test` (3/3) → ön yüz build + 12 vitest; paket modundaki host gerçek
PostgreSQL'de açıldı (kategori/ürün oluşturma, tekillik 409). §6'daki "3-5 komut" akışı böylece çalışır: `ozfw init`,
`ozfw gen`, `dotnet test`, `dotnet run`. **Kalan (Aşama 6b):** justERP pilotu (ADR-0008 için takım kararı), paketlerin iç
NuGet beslemesine yayımlanması (CI yok), `ozfw add entity|command` yardımcıları.

Toplam ~13-19 hafta. **Asgari değerli dilim** (aşama 0-2 + 6, frontend'siz, monolit-only): ~7-10 hafta; justERP'de
kalan tanım tablolarını ve belge iskeletlerini üretmeye yeter.

---

## 8. Riskler

| Risk | Etki | Azaltma |
|---|---|---|
| Model DSL'i büyüyüp ikinci bir programlama diline dönüşmesi | Model yazmak kod yazmaktan zorlaşır | Kural gövdeleri modele **girmez** (yalnızca kanca adı); `kind` sayısı az tutulur (tanim/belge/defter) |
| Üretilen kod ile elle yazılanın sınırının bulanması | Yeniden üretim elle yazılanı ezer ya da üretim terk edilir | Generation gap (partial + kanca) + manifest + CI'da `ozfw check` |
| Mikroservis topolojisinin "bedava" sanılması | Dağıtık hata, tutarlılık, izleme maliyeti | Varsayılan modüler monolit; mikroservis yalnızca ölçeklenme/ekip ihtiyacı kanıtlanınca; olay tüketicileri baştan idempotent |
| justERP ile OzFW'nin birbirinden ayrışması | İki bakım yükü | Aşama 1'de justERP BuildingBlocks'u OzFW paketine taşınır, justERP onu NuGet'ten kullanır (ya da tersi: OzFW justERP'ninkini referans alır) — tek kaynak |
| Frontend yığınının eskimesi (React 18, PrimeReact 10, formik) | Üretilen kodun hemen teknik borç olması | FE pack yazılmadan önce yığın kararı (React 19, TanStack Form/react-hook-form) netleşmeli |
| `kind` tahmininin yanlış olması (`--from-db`) | Yanlış iskelet | Taslak her zaman insan onayından geçer; `import` hiçbir zaman doğrudan kod üretmez |

---

## 9. Karar önerisi

1. **Aşama 0'ı hemen yap** (.NET 10, merkezi paket yönetimi) — bağımsız, düşük risk, justERP'yle hizalar.
2. OzFW'nin konumunu "**topoloji bağımsız modüler çatı + pack tabanlı üretici**" olarak güncelle (README'deki
   "modüler mikroservis altyapısı" tanımı yerine); bugünkü USBS düzeni `classic-usbs` pack'i olarak korunur.
3. Modüler çekirdeği justERP'den hasat et, sıfırdan yazma; ADR-0008'in 3. maddesi ("en az 3 modülde kalıplar
   oturunca") bu işin tetikleyicisi — Stok ve Platform modülleri hazır, Cari sürüyor.
4. Pilotu justERP'nin henüz başlanmamış bir modülünde yap ve ölç: üretilen satır oranı, elle yazılan satır, süre.
   Sonuç ADR-0008'i günceller (OzFW justERP'ye girer ya da girmez).
