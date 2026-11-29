# OzFW

**.NET 10 (LTS) için modüler mikroservis altyapısı ve model tabanlı kod üretici.**

OzFW iki problemi birlikte çözmeyi hedefler:

1. **Altyapı seçimini koddan ayırmak.** Mesaj kuyruğu (RabbitMQ ya da Kafka), loglama (ELK, Graylog ya da
   yalnızca konsol/OTLP), önbellek (Redis) ve veritabanı yapılandırmayla seçilir; servis kodu bunlardan habersizdir.
2. **Tekrarlayan katman kodunu yazmamak.** Analiz ekibinden gelen veri modeli (JSON, CSV ya da dbdiagram/Mermaid
   diyagramı) tek komutla PostgreSQL tablolarına (DDL) ve entity → EF eşlemesi → DTO → repository → servis →
   validation → REST API zincirinin tamamına dönüşür.

Sonuç: her bileşenin bir örneğinin bulunduğu, yeni servislerin üretilerek çoğaltıldığı bir mikroservis iskeleti.
Repo içindeki **USBS** uygulaması bu altyapının örnek kullanımıdır.

> **Durum:** Aktif geliştirme. Çekirdek katmanlar, kod üretici ve örnek modüller çalışır ve testlidir;
> bazı bileşenler henüz iskelet halindedir (aşağıdaki tabloya bakın). AppHost'un tüm servisleri tek noktadan
> yönetme modu yeniden tasarlanmayı bekliyor.

---

## İçindekiler

- [Hızlı başlangıç](#hızlı-başlangıç)
- [Modelden servis üretmek](#modelden-servis-üretmek)
- [Repo yapısı](#repo-yapısı)
- [Framework bileşenleri](#framework-bileşenleri)
- [Modüler çekirdek (OzFw.Modular)](#modüler-çekirdek-ozfwmodular)
- [API sözleşmesi](#api-sözleşmesi)
- [Altyapı seçimi](#altyapı-seçimi)
- [Yol haritası](#yol-haritası)

---

## Hızlı başlangıç

**Gereksinimler:** .NET 10 SDK (sürüm `global.json`'da), PostgreSQL (servisleri veriyle çalıştırmak için).
RabbitMQ/Kafka, Redis ve ELK/Graylog isteğe bağlıdır.

```bash
git clone https://github.com/aozan88/ozfw.git
cd ozfw/Projects/backend/USBS
dotnet build USBS.sln
dotnet test --solution USBS.sln
```

Hedef çatı ve ortak derleme ayarları kökteki `Directory.Build.props`'ta, tüm paket sürümleri
`Directory.Packages.props`'ta (merkezi paket yönetimi) tutulur; csproj'lar sürüm içermez. Testler xUnit v3 ile
Microsoft.Testing.Platform üzerinde çalışır (`global.json` → `test.runner`).

Her API kendi profiliyle bağımsız çalışır:

```bash
cd USBS.Services/Ornek/USBS.Ornek.API
dotnet run --launch-profile Ornek.API-Development
# API arayüzü (Scalar): https://localhost:24300/scalar
# OpenAPI dokümanı:     https://localhost:24300/openapi/v1.json
```

Bağlantı dizesi `appsettings.Development.json` içindeki `ConnectionStrings:DefaultConnection` anahtarındadır.
Gerçek şifreleri repoya yazmayın; `dotnet user-secrets` ya da ortam değişkeni (`ConnectionStrings__DefaultConnection`) kullanın.

| Servis | Profil | Port (HTTPS) |
|---|---|---|
| Ortak.API | `Ortak.API-Development` | 24100 |
| Sistem.API | `Sistem.API-Development` | 24200 |
| Ornek.API (üretilmiş) | `Ornek.API-Development` | 24300 |

---

## Modelden servis üretmek

Kod üretici `Frameworks/OzFw/OzFw.CodeGenerator/OzFw.ScribanCodeGen` altındadır. Ayrıntılı belge: [docs/codegen.md](docs/codegen.md).

**Başka bir çözümde (ozfw aracı).** Üretici `OzFw.Tool` adlı bir `dotnet tool`'dur; üretilen kod `OzFw.Modular*` NuGet
paketlerine bağlanır (paketleme: [docs/codegen.md](docs/codegen.md#araç-ozfw-ve-paketler)). Boş bir klasörden çalışan
bir çözüme dört komut:

```bash
ozfw init --namespace Erp --module Satis      # topoloji, örnek model, global.json, Directory.*.props, sln
ozfw gen                                      # modüller (backend + ön yüz) + host
dotnet test --solution Projects/backend/Erp/Erp.sln
dotnet run --project Projects/backend/Erp/Hosts/Erp.Hosts.Api
```

Bu repo içinde aşağıdaki örneklerde araç yerine `dotnet run --project .../OzFw.ScribanCodeGen --` kullanılır.

**1. Modeli yazın** (ya da analiz ekibinin diyagramını/CSV'sini olduğu gibi kullanın). Aynı modelin dört biçimi
[`samples/codegen/`](samples/codegen) altında; dördü birebir aynı çıktıyı verir.

```dbml
// module: Ornek
Table ornek.urun {
  id uuid [pk]
  ad varchar(150) [not null, note: 'Ürün adı']
  fiyat decimal(18,2) [not null]
  stok int
  kategori_id uuid [not null, ref: > ornek.kategori.id]
}
```

**2. Üretin** (repo kökünden):

```bash
dotnet run --project Frameworks/OzFw/OzFw.CodeGenerator/OzFw.ScribanCodeGen -- --model samples/codegen/ornek.dbml --dry-run
dotnet run --project Frameworks/OzFw/OzFw.CodeGenerator/OzFw.ScribanCodeGen -- --model samples/codegen/ornek.dbml
```

**3. Çıktı:**

- `sql/<modul>/_all.sql` — bağımlılık sırasıyla tablolar, FK'ler, index'ler, açıklamalar. Migration yok:
  script review edilip veritabanına uygulanır; birden çok kez çalıştırılabilir.
- `Projects/backend/USBS/...` — entity, EF eşlemesi, DTO, repository, servis, validation, controller, DI kayıtları
  ve ilk çalıştırmada modülün API/Application/Data projeleri (sln'e eklenir).

`*.g.cs` dosyaları her üretimde yenilenir; tüm sınıflar `partial` olduğundan özel iş kuralları ayrı dosyalara
yazılır ve korunur. Testler, EF'in beklediği şemanın üretilen SQL ile kolon/tip/kısıt bazında aynı olduğunu doğrular.

**Modüler modül (OzFw.Modular).** Aynı üretici `modular-rest` paketiyle, YAML modülden topolojiden bağımsız bir modül
üretir: tanım (CRUD), belge (başlık + satır, durum makinesi, `onayla`/`iptal` gibi komutlar, outbox'a olay) ve defter
(yalnızca ekleme, ters kayıt, bakiye projeksiyonları) aggregate'leri; belge numara serisi, olay tüketicileri (inbox ile
idempotent), Contracts sorguları, izinler, modüller arası referans doğrulaması, `dotnet ef` için design-time factory,
Contracts ve mimari test projesi.

```bash
dotnet run --project Frameworks/OzFw/OzFw.CodeGenerator/OzFw.ScribanCodeGen -- --model samples/modular/stok.yaml
dotnet run --project Frameworks/OzFw/OzFw.CodeGenerator/OzFw.ScribanCodeGen -- --model samples/modular/stok.yaml --check   # CI
```

Çıktı `Projects/backend/USBS/Modules/Stok/`; paketler, YAML yazımı ve kancalar için [docs/codegen.md](docs/codegen.md).

**Ön yüz.** Modelde `frontend: react-prime` varsa aynı komut React + PrimeReact ön yüzünü de üretir
(`Projects/frontend/USBS/`): modelden TS tipleri ve API istemcisi, tanım/belge/defter/projeksiyon sayfaları (liste, form,
satır tablosu, durum rozeti, komut düğmeleri, ters kayıt), lookup'lar, menü, route'lar ve testler.

```bash
cd Projects/frontend/USBS && npm install && npm run dev    # /api → OZFW_API (varsayılan http://localhost:5000)
```

**Tüm çözüm tek komutla (topoloji).** `ozfw.topology.yaml` modelleri ve hangi host'un hangi modülleri taşıdığını söyler;
`--topology` tüm modülleri (backend + ön yüz) ve host projelerini üretir. Host geliştirmede tüm izinleri veren geçici bir
kimlik (`POST /api/dev/token`) ve migration'sız tablo kurulumu ile hemen çalışır:

```bash
dotnet run --project Frameworks/OzFw/OzFw.CodeGenerator/OzFw.ScribanCodeGen -- --topology samples/modular/ozfw.topology.yaml
dotnet run --project Projects/backend/USBS/Hosts/USBS.Hosts.Api        # PostgreSQL: appsettings.Development.json
```

**Var olan veritabanından başlamak.** `import --from-db` PostgreSQL şemasını okuyup şema başına taslak YAML yazar
(tanım/belge/defter tahmini, satır tabloları, numara serisi, projeksiyonlar, referanslar; gözden geçirilecek noktalar
yorum olarak). Taslak gözden geçirildikten sonra yukarıdaki gibi üretilir:

```bash
dotnet run --project Frameworks/OzFw/OzFw.CodeGenerator/OzFw.ScribanCodeGen -- import --from-db env:OZFW_DB --out model/
```

---

## Repo yapısı

```
Frameworks/OzFw/                Yeniden kullanılabilir framework (NuGet'e çıkarılabilir katman)
  OzFw.BaseEssentials/            İstek/yanıt modelleri, filtre motoru (ApplyQuery), yardımcılar
  OzFw.BaseInfrastructure/        GenericRepository, soft-delete, audit'li DbContext
  OzFw.ServiceBase/               BaseService (Mapster'lı CRUD), RuleSet validation
  OzFw.ApiBase/                   BaseController (8 standart POST uç)
  OzFw.EventManagement/           IEventBus + RabbitMQ / Kafka
  OzFw.Logging/                   Serilog, ELK, Graylog
  OzFw.Caching/                   IKonCache + Redis
  OzFw.CodeGenerator/             Model → şablon paketleri (Packs/classic-usbs, Packs/modular-rest, Packs/react-prime)
  ...                             Notification, FileManagement, Localization, Configuration (iskelet)
Projects/backend/USBS/          Örnek uygulama
  USBS.Common/                    Ortak domain (entity'ler) ve altyapı
  USBS.Common.Dtos/               DTO'lar
  USBS.Components/                Framework bileşenlerinin uygulamaya bağlanması (provider'lar)
  USBS.ServiceDefaults/           Ortak kayıtlar: loglama, olay altyapısı, cache, OpenTelemetry
  USBS.Services/<Modül>/          Her modül: .API / .Application / .Data
    Ortak, Sistem                   Elle yazılmış örnekler
    Ornek                           Modelden üretilmiş örnek (classic-usbs)
  Modules/<Modül>/                Modüler modüller: <Kök>.Modules.<M> / .Contracts / .Tests
    Organizasyon, Stok              samples/modular/*.yaml modellerinden üretilmiş örnekler (modular-rest)
  Hosts/USBS.Hosts.Api/           samples/modular/ozfw.topology.yaml'dan üretilmiş modüler monolit host'u
  USBS.AppHost/                   Servisleri tek noktadan çalıştırma (yeniden tasarlanacak)
  USBS.Tests/                     Framework, kod üretici ve EF/DDL tutarlılık testleri
Projects/frontend/USBS/         Modüllerden üretilmiş ön yüz (react-prime; React + PrimeReact + TanStack)
docs/                           Kod üretici belgesi ve model şeması
samples/codegen/                Aynı modelin JSON / CSV / DBML / Mermaid biçimleri
samples/modular/                Modüler modül modelleri (YAML)
.ozfw/manifest.json             Üretilmiş dosyaların özetleri (elle değişiklik tespiti, --check)
sql/                            Üretilmiş DDL script'leri
```

Her modül aynı katman düzenini izler:

```
<Modül>.API            Controllers (BaseController), Program, Extensions
<Modül>.Application    Business (servisler), Contract (repository arayüzleri), Validations, Mappings, Registration
<Modül>.Data           Persistence (DbContext, EF eşlemeleri), Repositories, Registration
```

---

## Framework bileşenleri

| Bileşen | Durum | Açıklama |
|---|---|---|
| `OzFwBaseModels` | ✅ | `BaseRequestDto<T>`, `BaseResponseDto<T>`, `BaseGetByIdDto`, filtre/sıralama modelleri, `DurumEnum`, `[DtoField]` / `[EntityField]` |
| `OzFwBaseHelpers` | ✅ | `ApplyQuery`: iç içe and/or filtre ağacı, koleksiyonlarda Any/All, `in` / `between` / `isnull`, çoklu sıralama, sayfalama; EF'te parametreli sorgu üretir |
| `OzFwBaseInfrastructure` | ✅ | `GenericRepository<T>` (filtreli listeleme, toplu ekle/güncelle/sil), `ISoftDeletable` ile soft-delete, oluşturan/değiştiren bilgisini dolduran `OzFwDbContext` |
| `OzFw.ServiceBase` | ✅ | `BaseService<TEntity, TDto>`: tüm CRUD hazır, override ile özelleştirilir; RuleSet'li istek validation'ları |
| `OzFw.ApiBase` | ✅ | `BaseController`: getById, getAll, create, manyCreate, update, manyUpdate, deleteByFilter, delete; `AddOzFwControllers()` |
| `OzFw.CodeGenerator` | ✅ | YAML / JSON / CSV / DBML / Mermaid → şablon paketleri: `classic-usbs` (PostgreSQL DDL + USBS katmanları), `modular-rest` (OzFw.Modular modülü: tanım/belge/defter), `react-prime` (React + PrimeReact ön yüzü); manifest + `--check`; `import --from-db` (PostgreSQL → taslak YAML) |
| `OzFw.EventManagement` | ✅ | `IEventBus`; RabbitMQ ve Kafka uygulamaları |
| `OzFw.Logging` | ✅ | Serilog yapılandırması, Elasticsearch (isteğe bağlı), Graylog |
| `OzFw.Caching` | ✅ | `IKonCache`, Redis uygulaması |
| `OzFw.Modular.Abstractions` | ✅ | Bağımlılıksız: `Entity`/`AggregateRoot`/`AuditableAggregateRoot`, `ISoftDeletable`, `Result`/`Error`, `IIntegrationEvent`, `IUnitOfWork`, sayfalama, `PermissionDefinition`. Modüllerin Contracts projeleri yalnızca buna bağlanır |
| `OzFw.Modular` | ✅ | Modüler çekirdek: `IOzFwModule` + topoloji doğrulaması, modül route öneki ve açık/kapalı filtresi, modül başına OpenAPI; `ModuleDbContext` (şema, iş birimi, soft-delete) + outbox/inbox + takılabilir `IOutboxDispatcher`; JWT + `[HasPermission]`; `ApiResponse<T>` zarfı (bkz. [Modüler çekirdek](#modüler-çekirdek-ozfwmodular)) |
| `OzFw.Modular.Testing` | ✅ | Modül sınırı kuralları (başka modülün iç assembly/namespace'i, domain → altyapı, Contracts bağımlılıkları) |
| `OzFw.Notification` | 🚧 | Mail, SMS, SignalR — yalnızca ayar sınıfları |
| `OzFw.FileManagement`, `OzFw.Localization`, `OzFw.Configuration` | 🚧 | İskelet |
| `OzFw.Security`, `OzFw.Reporting`, `OzFw.Containerization` | 📝 | Planlandı |

---

## Modüler çekirdek (OzFw.Modular)

Modül bir kütüphanedir, host bir dağıtım kararıdır: aynı modül tek süreçte (modüler monolit) ya da ayrı serviste
çalışır, kod değişmez. Çekirdek justERP'nin BuildingBlocks'undan hasat edildi
([fizibilite §3](docs/fizibilite-moduler-uretim.md#3-hedef-topoloji-bağımsız-modül)).

```csharp
public sealed class StokModule : IOzFwModule
{
    public string Name => "Stok";
    public string Schema => "stok";
    public string? RoutePrefix => "api/stok";              // internal controller'lar ve minimal uçlar bu önekle
    public IReadOnlyList<string> DependsOn => ["Organizasyon"];

    public void Register(IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<StokDbContext>(this);  // ConnectionStrings:Stok → yoksa ConnectionStrings:Default
        services.AddIntegrationEventHandler<SiparisOnaylandi, StokRezervasyonu>();
        services.AddPermissionDefinitions(StokPermissions.All);
    }

    public Task InitializeAsync(IServiceProvider sp, CancellationToken ct) => sp.MigrateModuleAsync<StokDbContext>(ct);
}

// Host (Program.cs): modül listesi açık; topoloji geçersizse (eksik/döngüsel bağımlılık, yinelenen şema) başlamaz.
IOzFwModule[] modules = [new OrganizasyonModule(), new StokModule()];
builder.Services.AddOzFwModularWeb().AddOzFwSecurity(builder.Configuration).AddOzFwModuleOpenApi(modules);
builder.AddOzFwModules(modules);
var app = builder.Build();
app.UseExceptionHandler(); app.UseAuthentication(); app.UseAuthorization();
app.MapOzFwModules();   // controller'lar + modül uçları
app.MapOpenApi();       // /openapi/stok.json, /openapi/organizasyon.json
await app.InitializeOzFwModulesAsync();   // bağımlılık sırasıyla migration + seed
```

- **İş birimi + outbox:** komut değişiklikleri ve `db.AddIntegrationEvent(...)` tek `SaveChangesAsync`'te yazılır;
  `OutboxProcessor` olayları `IOutboxDispatcher`'a verir. Varsayılan süreç içi dağıtıcıdır (işleyici başına
  tekrar-çalışmaz takibi, üstel geri çekilme); ayrı servislerde `UseOutboxDispatcher<T>()` ile broker dağıtıcısı takılır.
- **İdempotent tüketici:** `if (!await db.TryBeginInboxAsync(e, nameof(Isleyici), ct)) return;`
- **İzinler:** `[HasPermission("stok.fis.onay")]`; kullanıcı izinlerini `IUserPermissionProvider` (kimlik modülü) verir.
- **Mimari testler:** `ModuleArchitectureRules` her modül için sınır ihlallerini listeler.

---

## API sözleşmesi

Tüm uçlar `POST api/<Entity>/<işlem>` biçimindedir ve aynı zarfı kullanır.

**Listeleme** — `POST api/Urun/getAll`

```json
{
  "clientId": "5f0c...",
  "page": 1,
  "size": 20,
  "filter": {
    "logic": "and",
    "filters": [
      { "field": "fiyat", "operator": "gte", "value": 100 },
      { "logic": "or", "filters": [
          { "field": "ad", "operator": "contains", "value": "elma" },
          { "field": "kategori.ad", "operator": "eq", "value": "Meyve" } ] }
    ]
  },
  "sort": [ { "field": "ad", "dir": "ASC" } ]
}
```

Operatörler: `eq`, `neq`, `lt`, `lte`, `gt`, `gte`, `contains`, `doesnotcontain`, `startswith`, `endswith`,
`in`, `between`, `isnull`, `isnotnull`. Metin karşılaştırmaları büyük/küçük harf duyarsızdır. `size: -1` tüm kayıtları döner.

**Ekleme / güncelleme** — `POST api/Urun/create`, `.../update`: `{ "clientId": "...", "payload": { ... } }`
**Tekil / silme** — `POST api/Urun/getById`, `.../delete`: `{ "clientId": "...", "payload": "<id>" }`

**Yanıt**

```json
{ "isSuccess": true, "mesaj": "", "pageNumber": 1, "size": 20, "count": 20,
  "totalRecordCount": 134, "totalTableCount": 900, "objectValue": [ ... ] }
```

Doğrulama hataları `400` ile `fieldNames` listesinde döner (ör. `"Payload.Ad: 'Ad' boş olmamalı."`); silme
işlemleri soft-delete'tir (`durum = -1`) ve silinmiş kayıtlar sorgulara gelmez.

---

## Altyapı seçimi

| Konu | Nasıl seçilir |
|---|---|
| Olay altyapısı | `EventBus:Provider` = `inmemory` (varsayılan, broker gerektirmez) / `rabbitmq` / `kafka` / `none`. Ayarlar `RabbitMqEventBus` / `KafkaEventBus` bölümlerinde. Servisler yalnızca `IEventBus`'a bağlıdır (`AddOzFwEventBus`) |
| Önbellek | `Cache:Provider` = `memory` (varsayılan) / `redis` (`Redis:ConnectionString`). Servisler `IKonCache`'e bağlıdır (`AddOzFwCache`) |
| Loglama | `Logging:Provider` = `graylog` (varsayılan) / `elk` / `none`. `ElasticConfiguration:Uri` boşsa Elasticsearch'e yazılmaz |
| Veritabanı | `ConnectionStrings:DefaultConnection` (PostgreSQL, Npgsql) |
| Gözlemlenebilirlik | Her API `AddServiceDefaults()` çağırır: OpenTelemetry (trace/metric/log), health check, service discovery, HTTP resilience. `OTEL_EXPORTER_OTLP_ENDPOINT` verilirse OTLP'ye aktarır. Development'ta `/health` ve `/alive` uçları açıktır |

> Kafka ve Redis uygulamaları şu an iskelet düzeyindedir (gerçek istemci bağlantısı yok); RabbitMQ gerçek istemcidir.
> Ayrıntı ve yol haritası: [docs/apphost-analiz.md](docs/apphost-analiz.md).

---

## Yol haritası

- **AppHost / tek noktadan yönetim:** hazır altyapıya (DB, kuyruk, cache, log) tek bir yapılandırmayla bağlanıp
  modelden üretilen servisleri birlikte ayağa kaldırma ve dağıtım çıktısı (docker-compose/Kubernetes) üretme.
- Olay altyapısı ve loglama için tek bir `Provider` ayarıyla seçim; consumer/worker örnekleri.
- Gizli bilgilerin (bağlantı dizeleri) user-secrets / ortam değişkenlerine taşınması.
- Kod üretici: Geometry alanlar, ters navigation'lar, benzersizlik index'leri, draw.io girdisi.
- Security (Keycloak/JWT), raporlama ve dosya yönetimi bileşenleri.
