# OzFw kod üretici

`Frameworks/OzFw/OzFw.CodeGenerator/OzFw.ScribanCodeGen` bir modül modelini (YAML, JSON, CSV, DBML ya da Mermaid) okur,
seçilen **şablon paketinin** kurallarıyla doğrular ve paketin tanımladığı dosyaları üretir. İki paket vardır:

| Paket | Çıktı | Desteklenen |
|---|---|---|
| `classic-usbs` (varsayılan) | USBS düzeni: entity/DTO ortak projelerde, modül başına API/Application/Data, `BaseService` + `BaseController`, **SQL DDL** (DB-first) | `kind: tanim` |
| `modular-rest` | [OzFw.Modular](README.tr.md#modüler-çekirdek-ozfwmodular) modülü: `IOzFwModule`, kendi şeması ve `ModuleDbContext`'i, REST + `ApiResponse<T>`, izinler, outbox ile olay yayını, Contracts ve mimari test projesi (code-first) | `tanim`, `belge`, `defter`, modüller arası `ref` |
| `react-prime` (ön yüz) | React + PrimeReact + TanStack ön yüzü: modelden TS tipleri ve API istemcisi, kind'a göre liste/form/belge/defter/projeksiyon sayfaları, menü, route'lar, testler. modular-rest uçlarıyla konuşur; modelde `frontend: react-prime` ile backend'le birlikte üretilir | modular-rest modelleri |

Örnekler:
- `samples/codegen/ornek.*` → `Projects/backend/USBS/USBS.Services/Ornek` ve `sql/ornek/` (classic-usbs)
- `samples/modular/stok.yaml` → `Projects/backend/USBS/Modules/Stok` (modular-rest; birim/stok kartı tanımı,
  malzeme fişi belgesi, stok hareketi defteri) ve `Projects/frontend/USBS` (react-prime)

## Araç (`ozfw`) ve paketler

Üretici `OzFw.Tool` adlı bir `dotnet tool`'dur (komut: `ozfw`); üretilen kodun bağlandığı kütüphaneler NuGet paketidir:
`OzFw.Modular.Abstractions` (Contracts), `OzFw.Modular` (modül, host), `OzFw.Modular.Testing` (mimari testler), `OzFw.Modular.RabbitMq` (mikroservis olay taşıma). Hepsi
aynı sürümü taşır (`Directory.Build.props` → `OzFwVersion`).

```bash
# Paketleri üret (iç NuGet beslemesine ya da bir klasöre)
dotnet pack Frameworks/OzFw/OzFw.Modular/OzFw.Modular.Abstractions -c Release -o artifacts/nupkg
dotnet pack Frameworks/OzFw/OzFw.Modular/OzFw.Modular -c Release -o artifacts/nupkg
dotnet pack Frameworks/OzFw/OzFw.Modular/OzFw.Modular.Testing -c Release -o artifacts/nupkg
dotnet pack Frameworks/OzFw/OzFw.Modular/OzFw.Modular.RabbitMq -c Release -o artifacts/nupkg   # mikroservis olay taşıma
dotnet pack Frameworks/OzFw/OzFw.CodeGenerator/OzFw.ScribanCodeGen -c Release -o artifacts/nupkg
dotnet tool install --global OzFw.Tool --add-source artifacts/nupkg
```

| Komut | Ne yapar |
|---|---|
| `ozfw init [--namespace Kök] [--module Ad] [--dir klasör] [--feed klasör\|url]` | Yeni çözüm: `ozfw.topology.yaml`, `model/<modül>.yaml` (örnek tanımlar), `global.json` (test: Microsoft Testing Platform), `Directory.Build.props` (net10.0), `Directory.Packages.props` (merkezi paket yönetimi; OzFW ve üretilen kodun paket sürümleri, araçla uyumlu), `Projects/backend/<Kök>/<Kök>.sln`, `.gitignore`, `--feed` ile `nuget.config`. Var olan dosyaya dokunmaz (`--force` hariç) |
| `ozfw gen [seçenekler]` | Üretim. `--model`/`--topology` verilmezse `<root>/ozfw.topology.yaml`, sonra `<root>/model/ozfw.topology.yaml` |
| `ozfw check [seçenekler]` | `gen --check`: üretim güncel değilse 3 ile çıkar (CI) |
| `ozfw import --from-db ...` | Veritabanından taslak model (aşağıda) |
| `ozfw parola-ozeti <parola>` | Basit kimlik (`Kimlik:Kullanicilar`) için parola özeti |
| `ozfw --version`, `ozfw help` | Sürüm, komut listesi (argümansız çalıştırma da yardım gösterir) |

Yeni bir çözümde tipik akış:

```bash
ozfw init --namespace Erp --module Satis --feed \\sunucu\nuget
ozfw gen
dotnet test --solution Projects/backend/Erp/Erp.sln
dotnet run --project Projects/backend/Erp/Hosts/Erp.Hosts.Api
```

**OzFW kütüphanelerine referans (`--framework auto|project|package`):** varsayılan `auto`, kökte
`Frameworks/OzFw/OzFw.Modular` varsa (bu repo) göreli `ProjectReference`, yoksa `PackageReference` üretir. Üretilen proje
dosyaları sürüm yazmaz (merkezi paket yönetimi); paket modunda `Directory.Packages.props`'ta eksik olan paketler
`<PackageVersion .../>` satırlarıyla bildirilir (var olan bir çözüme, ör. justERP'ye eklerken). Proje dosyaları scaffold
olduğu için referans biçimi dosya ilk üretilirken belirlenir. classic-usbs paketi yalnızca bu repo içinde kullanılır
(bağlandığı OzFw.ServiceBase/ApiBase kütüphaneleri paketlenmiyor).

## Çalıştırma

Repo kökünden (araç kurulu değilken `dotnet run` ile; `ozfw <komut>` ile aynı):

```bash
dotnet run --project Frameworks/OzFw/OzFw.CodeGenerator/OzFw.ScribanCodeGen -- gen --model samples/codegen/ornek.dbml --dry-run
dotnet run --project Frameworks/OzFw/OzFw.CodeGenerator/OzFw.ScribanCodeGen -- gen --topology samples/modular/ozfw.topology.yaml   # tüm çözüm
```

Komutsuz yazım (`-- --model ...`) geriye uyum için çalışmaya devam eder.

| Seçenek | Açıklama |
|---|---|
| `--topology <dosya>` | `ozfw.topology.yaml`: listedeki tüm modelleri (backend + ön yüz) ve host projelerini tek seferde üretir; bkz. [Topoloji ve host'lar](#topoloji-ve-hostlar) |
| `--model <dosya>` | `.yaml` / `.yml` (modül modeli), `.json` (ara model), `.csv`, `.dbml` (dbdiagram.io), `.mmd` / `.mermaid` (erDiagram) |
| `--root <klasör>` | Repo kökü (varsayılan: geçerli klasör). Hedef yollar paketten gelir |
| `--pack <ad\|klasör>` | Şablon paketi (`classic-usbs`, `modular-rest` ya da `pack.yaml` içeren klasör). Modeldeki `pack` değerini geçersiz kılar |
| `--frontend <ad\|klasör>` | Ön yüz paketi (`react-prime`). Modeldeki `frontend` değerini geçersiz kılar; ikisi de yoksa ön yüz üretilmez |
| `--only sql,code,frontend` | Üretilecek hedefler. Varsayılan: paketlerin desteklediklerinin hepsi (`modular-rest` SQL üretmez). Bir kısmı seçilince diğer hedeflerin dosyaları "artık üretilmiyor" sayılmaz |
| `--dry-run` | Hiçbir dosya yazmaz, ne yazılacağını listeler |
| `--check` | Hiçbir dosya yazmaz; üretim modelle uyuşmuyorsa ya da üretim dosyası elle değiştirilmişse `3` ile çıkar (CI için) |
| `--force` | Elle değiştirilmiş üretim dosyalarının da üzerine yazar |
| `--api-port <port>` | Yeni modülün HTTPS portu (HTTP = port+1), classic-usbs. Varsayılan: 24300 |
| `--no-sln` | Yeni projeleri sln'e eklemez |
| `--module`, `--schema`, `--namespace` | Model dosyasındaki değerleri geçersiz kılar |
| `--export-model <dosya.json>` | Normalize edilmiş modeli JSON olarak yazar (diyagram/CSV/YAML → ara model) |

Satır durumları: `yeni`, `güncellendi`, `değişmedi`, `korundu` (scaffold dosyası zaten var, dokunulmadı),
`atlandı` (üretim dosyası elle değiştirilmiş; `--force` olmadan yazılmaz), `artık üretilmiyor` (önceki üretimde vardı,
model/paket değişince düştü; silinmez, bildirilir).

Çıkış kodları: `0` başarılı, `1` model okunamadı ya da doğrulanamadı (tüm hatalar listelenir), `2` hatalı kullanım,
`3` `--check` sapma buldu. Argümansız çalıştırma komut listesini gösterir; eski (sabit listeli) şablon demosu yalnızca `eski-ornek` komutuyla çalışır.

### Manifest ve sapma

Üretici yazdığı her `.g` dosyasının içerik özetini `<root>/.ozfw/manifest.json` içinde modül başına tutar. Bir üretim
dosyası son üretimden sonra elle değiştirildiyse (başlığı korunsa bile) özet tutmaz: dosya `atlandı` olur ve `--check`
sapma bildirir. Manifest'te kaydı olmayan dosyalarda eskisi gibi `<auto-generated>` başlığına bakılır. Scaffold dosyaları
manifest'e girmez (geliştiriciye aittir). Manifest repo'ya commit edilir; CI'da `--check` çalıştırılır.

## Şablon paketleri

Paket `Packs/<ad>/pack.yaml` + `Packs/<ad>/templates/*.sbn` klasörüdür (üretici çıktısına kopyalanır; kendi paketiniz
için `--pack <klasör>`). `pack.yaml`:

```yaml
name: modular-rest
sql: false                      # --only sql desteklenir mi (DB-first)
rules:                          # paketin modelden beklediği kurallar (normalizer'a gider)
  kinds: [tanim, belge, defter]
  crossModuleRefs: true
  plural: tr                    # DbSet adı: Birim → Birimler ("s": Name + "s")
  baseType: AuditableAggregateRoot
  reservedFields: [Id, CreatedAt, CreatedBy, UpdatedAt, UpdatedBy, IsDeleted, ...]
variables:                      # sırayla hesaplanır, şablonlarda v.<ad>
  ns: "{{ m.NamespaceRoot }}.Modules.{{ m.Name }}"
  project: "Projects/backend/{{ m.NamespaceRoot }}/Modules/{{ m.Name }}/{{ v.ns }}"
solution: "Projects/backend/{{ m.NamespaceRoot }}/{{ m.NamespaceRoot }}.sln"
solutionFolder: "Modules/{{ m.Name }}"
outputs:
  - { scope: entity, template: entity, path: "{{ v.project }}/Domain/{{ e.Name }}.g.cs" }      # her aggregate
  - { scope: entity, template: entity_stub, path: "...", scaffold: true }                        # yalnızca yoksa
  - { template: contracts, path: "...", when: "m.HasContracts" }                                 # koşullu
```

Şablonlarda `m` (modül görünümü), `e` (entity kapsamında aggregate), `h` (consumer kapsamında olay işleyicisi), `p`
(projection kapsamında defter projeksiyonu), `v` (değişkenler) ve `relroot <yol>` (repo köküne göreli `..\..`)
kullanılır. Scaffold olmayan `.cs`, `.ts` ve `.tsx` dosyalarına `<auto-generated>` başlığı eklenir. `raw: true` çıktısı
şablondan geçmeden kopyalanır (`template` uzantısıyla verilir; JSX'teki `{{ }}` Scriban'la çakışmasın diye).

Ön yüz paketi `target: frontend` ve konuşabildiği backend paketleri için `requires: [modular-rest]` taşır; model hâlâ
backend paketinin kurallarıyla doğrulanır, ön yüz paketi yalnızca dosya üretir.

## YAML model

Modül başına bir dosya; alan adları camelCase yazılabilir (PascalCase'e çevrilir), bilinmeyen anahtar satır numarasıyla
reddedilir. Kısa alan yazımı: `tip` nullable, `tip!` zorunlu; `ref(Hedef)` / `ref(Modul.Hedef)` referans.

```yaml
module: Stok
displayName: Stok Yönetimi
pack: modular-rest
frontend: react-prime              # isteğe bağlı: ön yüz de üretilir (Projects/frontend/<namespace>)
dependsOn: [Organizasyon]          # modüller arası ref yalnızca bunlara
permissions:
  - tanim.okuma: Stok tanımlarını görüntüle      # tam kod: stok.tanim.okuma
  - fis.onay
events:
  consumes:                        # inbox ile idempotent işleyici iskeleti (gövde elle)
    - MalzemeFisiOnaylandi: { handler: FisOnayHareketleri }       # bu modülün olayı
    - Irsaliye.IrsaliyeOnaylandi: { handler: IrsaliyeHareketleri }  # dependsOn'daki modülün olayı
queries:                           # Contracts'ta IStokSorgulari (gövde elle); imza tırnaklı yazılır
  - "stokBakiyesi(stokKartiId: Guid, depoId: Guid) -> decimal"
aggregates:
  - name: Birim                    # kind: tanim (varsayılan)
    permissions: { read: tanim.okuma, write: tanim.yazma }
    fields:
      kod: string(20)!
      ad: string(100)!
    unique: [kod]                  # bileşik: "depoId+kod"
    ui:                            # ön yüz: lookup'ta görünen alan, liste kolonları, Türkçe başlık/etiketler
      display: ad
      list: [kod, ad]
      title: Birimler              # sayfa/menü başlığı; yoksa addan ("Birim")
      item: Birim                  # tek kayıt ("Yeni birim")
      labels: { kod: Kod, ad: Adı }   # alan, durum ve komut adı → etiket; yoksa addan ("KdvOrani" → "Kdv orani")
  - name: MalzemeFisi
    kind: belge
    route: malzeme-fisleri         # varsayılan: DbSet adının kebab-case hali
    numbering: { series: MF, dateField: tarih }   # Numara: MF2026000001 (yearly: true, digits: 6 varsayılan)
    fields:
      tarih: date!
      depoId: ref(Organizasyon.Depo)!   # başka modül: FK yok, ExternalReferences ile doğrulanır
    lines:
      name: MalzemeFisiSatiri      # başlık FK'sı (MalzemeFisiId) ve Sira otomatik
      fields:
        stokKartiId: ref(StokKarti)!    # aynı modül: FK (restrict)
        miktar: decimal(18,4)!
    states: [Taslak, Onayli, Iptal]     # ilk durum başlangıç; yalnızca onda düzenlenir/silinir
    commands:
      - onayla: { from: Taslak, to: Onayli, permission: fis.onay, raises: MalzemeFisiOnaylandi }
  - name: StokHareket
    kind: defter                   # yalnızca ekleme + ters kayıt
    fields: { tarih: date!, stokKartiId: ref(StokKarti)!, miktar: "decimal(18,4)!" }
    projections:                   # her eklemede aynı kayıt işleminde güncellenen özet tablo
      - StokBakiye: { by: [stokKartiId, depoId], sum: [miktar], title: Stok bakiyeleri }
```

Satır varlığında da `ui: { labels: { ... } }` verilebilir.

Uzun alan yazımı: `kod: { type: string(20), required: true, description: ..., column: ..., onDelete: cascade }`.
`{ }` akış yazımında virgüllü tipler (`decimal(18,4)`) tırnaklanmalıdır; blok yazımda gerekmez.

Doğrulama (hepsi tek seferde listelenir): paketin desteklemediği `kind`; `lines/states/commands` yalnızca belgede;
komutun `from/to` durumları `states` içinde; izinler `permissions` listesinde; modüller arası `ref` için `dependsOn`;
satır varlığına `ref` verilemez; aynı olay iki komutta yayınlanamaz; `numbering` yalnızca belgede, `projections` yalnızca
defterde (`sum` decimal alanlar); tüketilen yerel olayı bir komut yayınlamalı, başka modülün olayı için `dependsOn`;
sorgu tipleri skaler (string, int, decimal, bool, Guid, DateOnly ...; `?` nullable); `Durum`, `Numara`, `Sira`,
`<Belge>Id`, `TersKaydiId` ve taban alanları ayrılmıştır; `ui.labels` anahtarları alan, `Numara`/`Durum`, durum ya da
komut adı olmalı; ön yüz paketi backend paketini (`requires`) desteklemeli.

## Girdi formatları

Aynı modelin dört formatı `samples/codegen/` altında; dördü de birebir aynı ara modeli ve DDL'i üretir (testle doğrulanır).

- **JSON**: ara modelin kendisi, şema `docs/codegen-model.schema.json`.
- **CSV**: her satır bir alan. Başlık `entity,field,type,nullable,length,precision,scale,fk_target,description`
  (isteğe bağlı `column`, `dto_name`, `on_delete`). Ayraç `,` ya da `;` (Excel TR). Modül `# module: Ornek` satırıyla verilir.
- **DBML**: `Table şema.tablo { ... }`, kolon ayarları (`not null`, `note`, `ref: > t.id`), `Ref:` satırları
  (`[delete: cascade]`), `Enum` blokları. DBML'de kolonlar varsayılan olarak nullable'dır. `indexes` blokları şimdilik atlanır.
- **Mermaid erDiagram**: `tip ad [PK|FK] "yorum"`. Alanlar varsayılan olarak zorunludur. Yorumda `;` ile ayrılmış
  yönergeler: `nullable`, `maxLength: 100`, `precision: 18,2`, `ref: Hedef`, `onDelete: cascade`, kalan metin açıklamadır.
  FK'nin zorunluluğu kardinaliteden gelir (`||` zorunlu, `|o` isteğe bağlı). İlişki etiketi FK kolonunun adı olabilir.

Diyagram ve CSV'de `snake_case` / `UPPER` adlar PascalCase'e çevrilir (`ust_kategori_id` → `UstKategoriId`).
BaseEntity kolonları (`id`, `olusturulma_tarihi` ...) yazılabilir, okuyucu bunları atlar. İlişkiler yalnızca
hedefin `id` kolonuna olabilir; çoka-çok ilişki için ara entity tanımlanmalıdır.

## Veritabanından taslak model (`import --from-db`)

Var olan bir PostgreSQL veritabanını okur ve **şema başına bir taslak YAML** yazar (şema = modül). Komut kod üretmez:
taslak gözden geçirilir, şemada bulunmayan bilgiler eklenir, sonra normal üretime (`--model`) verilir.

```bash
# Parolayı komut geçmişine yazmamak için bağlantı dizesi ortam değişkeninden okunabilir
export OZFW_DB="Host=localhost;Database=erp;Username=...;Password=..."
dotnet run --project Frameworks/OzFw/OzFw.CodeGenerator/OzFw.ScribanCodeGen -- import --from-db env:OZFW_DB --out model/
dotnet run --project Frameworks/OzFw/OzFw.CodeGenerator/OzFw.ScribanCodeGen -- import --from-db env:OZFW_DB --schemas stok --out -   # stdout
dotnet run --project Frameworks/OzFw/OzFw.CodeGenerator/OzFw.ScribanCodeGen -- --model model/stok.yaml --dry-run
```

Seçenekler: `--schemas a,b` (varsayılan: kullanıcı tablosu olan tüm şemalar), `--pack` (varsayılan `modular-rest`;
taban kolonlarını, desteklenen kind'ları ve modüller arası ref kuralını belirler), `--namespace`, `--force` (var olan
taslağın üzerine yazar; varsayılan olarak var olan dosyaya dokunulmaz), `--dry-run`. Bağlantı yalnızca okur; çıktıda
parola gösterilmez.

Okunanlar (`pg_catalog`): tablolar (bölüm ve eklenti tabloları hariç), kolonlar, PK, FK (`ON DELETE` dahil), tekil kısıt
ve tekil index'ler (kısmi koşul ve ifade bilgisiyle), tablo/kolon açıklamaları (`COMMENT ON` → `description`).
OzFW'nin kendi tabloları (`outbox_messages`, `outbox_consumers`, `inbox_messages`, `number_series`, migration geçmişi)
atlanır.

**Kind tahmini** (gerekçe taslakta yorum olarak yazılır):

| Durum | Sonuç |
|---|---|
| `<başlık>_satiri` / `_satir` / `_kalemi` / `_detay` / `_line` / `_item` adlı, başlığa FK'lı tablo | başlık `kind: belge`, tablo onun `lines`'ı; başlık FK'sı ve `sira` kolonu üretilir, modele alınmaz |
| Belgede `numara` (string) kolonu | `numbering: { series: <tahmin>, dateField: <tarih> }`; seri öneki ad baş harflerinden (MalzemeFisi → MF), düzeltin |
| `ters_kaydi_id` kolonu | `kind: defter` (kesin) |
| Adı `hareket` / `defter` / `ledger` / `journal` / `movement` / `transaction` içeren, tarih kolonlu tablo | `kind: defter` (tahmin) |
| Kolonları bir defterin alt kümesi olan (gruplama + decimal toplam), FK ile referans verilmeyen tablo | o defterin `projections` öğesi |
| Diğerleri | `tanim` |

**Eşleme:** taban kolonları pakete göre atlanır (modular-rest: `id`, `created_at`, `created_by`, `updated_at`,
`updated_by`, `is_deleted`; eksik olanlar not edilir, ilk migration ekler). Aynı şemaya FK → `ref(X)` (`ON DELETE`
restrict değilse `onDelete`); başka şemaya FK → `ref(Modul.X)` + `dependsOn` (uyarı: modüller arası ref FK üretmez,
migration bu FK'yı kaldırır). FK'sı olmayan `x_id` uuid kolonu için başka bir şemada tek `x` tablosu varsa
`ref(Modul.X)` tahmin edilir (OzFW'nin modüller arası referansları böyle saklanır); aynı şemada ise yalnızca not
düşülür (ref FK ekleyeceği için). Tekil anahtarlar `unique`'e, `ad` / `unvan` / `kod` gibi alan `ui.display`'e gider.
Adı türetilen snake_case'e uymayan tablo/kolon (`"KOD"`, `MalzemeFisi`) `table:` / `column:` ile birebir korunur.

**Uyarılar** (`# UYARI:` satırları; üretilen kodun migration'ı şemayı değiştirebilir): `id` olmayan ya da uuid olmayan
PK (üretilen kod uuid `id` kullanır; bileşik PK tekil anahtar olur), desteklenmeyen tipler (`jsonb`, `time`, diziler ...
string alınır), PostgreSQL enum, `char(n)`, `money`, `real`, paketin beklemediği `timestamp` türü (modular-rest
`timestamptz`, classic-usbs `timestamp`), identity/generated kolonlar, bileşik FK, ifadeli ya da soft-delete dışı koşullu
tekil index, `ON DELETE SET DEFAULT`.

**Taslağa elle eklenenler:** `states` ve `commands` (belgede örnek yorum olarak durur; `durum` kolonu varsa alan olarak
alınır, states yazılınca silinir), `events` (`raises`, `consumes`), `queries`, `permissions` ve aggregate izinleri,
`displayName`, `route`, `ui.list`. Komut taslağı yazdıktan sonra okuyucu ve paket kurallarıyla doğrular; geçmeyen taslak
için hata listesini gösterir (dosya yine yazılır).

**Doğrulama:** `USBS.Tests` içindeki `DbImportTests`, `OZFW_TEST_POSTGRES` ortam değişkeni (veritabanı oluşturabilen bir
bağlantı) tanımlıysa Organizasyon ve Stok modüllerinin EF şemasını geçici bir veritabanına kurar, geri okur ve
`samples/modular/stok.yaml` ile alan alan aynı modelin çıktığını doğrular (değişken yoksa test atlanır).

## Üretilen DDL

- `sql/<modul>/_all.sql`: şema + tüm tablolar, FK bağımlılık sırasıyla (önce referans verilenler).
- `sql/<modul>/<tablo>.sql`: tek tablo; referans verdiği tablolar önceden var olmalı.
- Her tabloda BaseEntity kolonları, `pk_<tablo>`, FK constraint'leri (`fk_<tablo>_<kolon>`) ve FK index'leri
  (`ix_<tablo>_<kolon>`); açıklamalar `COMMENT ON` olarak yazılır.
- Script idempotenttir (`IF NOT EXISTS`); döngüsel FK'ler tablolardan sonra `DO $$ ... duplicate_object` bloklarıyla eklenir.
- `DateTime` → `timestamp` (DbContext'lerde `Npgsql.EnableLegacyTimestampBehavior` açık), enum → `integer`.

## Üretilen C# kodu (classic-usbs)

İki tür dosya vardır:

- **`*.g.cs`** (`// <auto-generated>` başlıklı): her çalıştırmada yeniden üretilir, elle düzenlenmez.
  Hepsi `partial`; özelleştirme aynı sınıfın `.g.cs` olmayan ayrı bir dosyasında yapılır.
- **Scaffold**: yalnızca yoksa oluşturulur, sonra size aittir — servis constructor'ı (`<E>Servis.cs`), `<M>DbContext.cs`,
  `MapsterConfig.cs`, üç csproj, `Program.cs`, `Extensions/<M>ApiProject.cs`, `launchSettings.json`, appsettings dosyaları.

Entity başına (`<M>` modül, `<E>` entity):

| Dosya | İçerik |
|---|---|
| `USBS.Common.Domain/<M>Entities/<E>.g.cs` | PascalCase alanlar, referans navigation'lar, `dtoName` için `[DtoField]` |
| `USBS.Common.Dtos/<M>Dtos/<E>Dto.g.cs` | DTO (enum'lar `int`) |
| `USBS.<M>.Data/Persistence/Configurations/<E>Configuration.g.cs` | Tablo/kolon adı ve tipi, PK/FK/index adları DDL ile aynı; `ConfigurePartial` kancası |
| `USBS.<M>.Data/Repositories/<E>Repository.g.cs`, `Application/Contract/I<E>Repository.g.cs` | `GenericRepository<E>` |
| `Application/Business/I<E>Servis.g.cs`, `<E>Servis.g.cs` | `BaseService<E, EDto>` (CRUD hazır; iş kuralları override ile) |
| `Application/Validations/<E>DtoValidation.g.cs` | Modelden kurallar (zorunlu, uzunluk, precision, zorunlu FK); `EkKurallar()` kancası |
| `USBS.<M>.API/Controllers/<E>Controller.g.cs` | `BaseController` — 8 POST uç |

Modül başına: `<M>DbContext.g.cs` (DbSet'ler), `BaseEntityColumns.g.cs`, `<M>DataRegistration.g.cs`
(`AddOrnekData`), `<M>ApplicationRegistration.g.cs` (`AddOrnekApplication`: servisler ve validator'lar),
`GeneratedMappings.g.cs` (yalnızca `dtoName` farkları; diğer alanları Mapster ada göre eşler).

İlk çalıştırmada yeni csproj'lar `USBS.sln` içinde mevcut `Services` klasörünün altına `<M>` klasörüyle eklenir
(yalnızca Debug/Release | Any CPU; diğer projelere dokunulmaz). Yeni API kendi profiliyle çalışır:
`dotnet run --launch-profile <M>.API-Development` (bağlantı dizesi `appsettings.Development.json`'da, şifresiz şablon).

Tutarlılık testleri (`USBS.Tests/CodeGen`): dört formatın aynı modeli vermesi, EF'in `GenerateCreateScript()` çıktısı
ile DDL'in kolon/tip/null/PK/FK/index bazında aynı olması, repo'daki üretilmiş dosyaların modelle güncel olması.

Şimdilik desteklenmeyenler: `Geometry` alanlar C# tarafında (yalnızca `--only sql`), ters (koleksiyon) navigation'lar
(`ConfigurePartial` içinde eklenebilir), DBML `indexes`/`unique`, çoka-çok ilişkiler (ara entity ile).

## Üretilen C# kodu (modular-rest)

`Projects/backend/<Kök>/Modules/<M>/` altında üç proje (ilk üretimde sln'e `Modules/<M>` klasörüyle eklenir):

| Proje | İçerik |
|---|---|
| `<Kök>.Modules.<M>` | İç proje. `Domain/<E>.g.cs` (davranışlı aggregate: `private set`, kurucu, `Guncelle`; belgede `Numara`, `Durum`, `Satirlar`, komut metotları; defterde `TersKaydiOlustur()` ve projeksiyon sınıfları), `Infrastructure/<M>DbContext.g.cs` (+ `dotnet ef` için `<M>DbContextDesignTimeFactory`) ve `Configurations/` (şema, tekil index `is_deleted = false` filtreli, yerel ref FK'leri, satırlar cascade), `Infrastructure/<M>ReferenceValidator.g.cs`, `Application/<E>Dtos.g.cs`, `<E>Validator.g.cs` (FluentValidation), `<E>Servisi.g.cs`, `Application/Handlers/<H>.g.cs`, `<M>Sorgulari.g.cs`, `Api/<E>Controller.g.cs`, `<M>Module.g.cs` (`IOzFwModule`), `Dependencies.g.props` |
| `<Kök>.Modules.<M>.Contracts` | `<M>Permissions.g.cs` (sabitler + `PermissionDefinition` listesi), `<M>Contracts.g.cs` (belge durum enum'ları, entegrasyon olayları), `I<M>Sorgulari.g.cs`. Yalnızca `OzFw.Modular.Abstractions`'a ve diğer Contracts'lara bağlı |
| `<Kök>.Modules.<M>.Tests` | `<M>ArchitectureTests.g.cs` (Domain → altyapı yok, Contracts bağımlılıkları, başka modülün iç assembly'si yok); kendi testleriniz aynı projede ayrı dosyalarda |

Uçlar (`/api/<m>/<route>`):

| Kind | Uçlar | Davranış |
|---|---|---|
| `tanim` | `GET` (sayfalı: `page`, `pageSize`, `sort`, `desc`), `GET {id}`, `POST`, `PUT {id}`, `DELETE {id}` | Tekillik (`409`), yerel/dış ref doğrulaması (`400`), yumuşak silme |
| `belge` | + `POST {id}/<komut>` | Başlık + satırlar tek istekte; `numbering` varsa oluştururken numara (aynı transaction'da sayaç); yalnızca ilk durumda düzenleme/silme (`409`); komut durum koruması, `raises` olayı aynı transaction'da outbox'a |
| `defter` | `GET`, `GET {id}`, `POST`, `POST {id}/ters-kayit` | Güncelleme/silme yok; düzeltme ters kayıtla (decimal alanlar eksi, `TersKaydiId`; bir kayıt bir kez, ters kayıt hiç çevrilemez — `409`). Her eklemede projeksiyonlar güncellenir |
| projeksiyon | `GET /<route>?<by alanları>` | Salt okunur, sayfalı; `by` alanlarıyla süzülür (ör. `/api/stok/stok-bakiyeler?stokKartiId=...`) |

**Liste filtresi:** her aggregate'in `GET` ucu `<Varlık>Filtresi`'ni sorgu dizesinden bağlar: `ara` (metin alanlarında,
numaralı belgede numarada da; büyük/küçük harf duyarsız, Türkçe `I/ı` dahil), referans ve evet/hayır alanlarında eşitlik
(`?birimId=...&aktif=true`), tarih alanlarında aralık (`?tarihBaslangic=2026-01-01&tarihBitis=2026-12-31`), belgede durum
(`?durum=Onayli`). Servisteki eski `ListeleAsync(istek, ct)` imzası korunur.

İzinler `[HasPermission(<M>Permissions.X)]` olarak uçlara konur (okuma/yazma ve komut başına). Modüller arası `ref`:
her modül kendi aggregate'leri için `<M>ReferenceValidator` (`IExternalReferenceValidator`) kaydeder; aynı süreçte
`ref(Organizasyon.Depo)` alanını Organizasyon modülü doğrular. Hedef modül host'ta yoksa (ya da ayrı serviste ve henüz
Contracts istemcisi yoksa) referans kabul edilir.

**Olay tüketimi** (`events.consumes`): her işleyici `IIntegrationEventHandler<T>`; üretilmiş `HandleAsync` önce inbox'a
bakar (aynı olay ikinci kez işlenmez), sonra elle yazılan `IsleAsync`'i çağırır ve değişiklikleri inbox kaydıyla tek
`SaveChanges`'te yazar. Defter servislerinin `EkleAsync`/`TersKaydiEkleAsync` metotları kaydetmeden çalışır; işleyici
birden çok hareketi tek kayıt işleminde yazar. Başka modülün olayı için o modülün Contracts projesi `Dependencies.g.props`
ile referans alınır (modül csproj'u bu dosyayı içe aktarır).

**Sorgular** (`queries`): Contracts'ta `I<M>Sorgulari`, iç uygulama `<M>Sorgulari` (gövdeler `<M>Sorgulari.cs`'te; yeni
sorgu eklenip gövdesi yazılmazsa derleme hatası hangi sorgunun eksik olduğunu söyler). Diğer modüller arayüzü DI'dan alır.

Elle yazılan kod scaffold dosyalarında partial metotlarla eklenir:

| Kanca | Yer |
|---|---|
| `partial void <Komut>Kurallari(ref Result sonuc)`, `<Komut>Sonrasi()` | `Domain/<E>.cs` |
| `partial void KaydetKurallari(Guid? id, <E>Kaydet istek, ref Error? hata)` | `Application/<E>Servisi.cs` |
| `partial void KurallariEkle()` | validator (ayrı partial dosya) |
| `private partial Task IsleAsync(<Olay> olay, CancellationToken ct)` | `Application/Handlers/<H>.cs` (`Db`, `Services`) |
| `public partial Task<T> <Sorgu>Async(...)` | `Application/<M>Sorgulari.cs` (`Db`) |
| `partial void RegisterModule(...)`, `ConfigureDatabase(...)` | `<M>Module.cs` (ek servisler) |
| `partial void ConfigurePartial(...)`, `ConfigureModulePartial(...)` | EF eşlemeleri (ayrı partial dosya) |

### Veritabanı (code-first)

SQL DDL üretilmez. Migration almak için (araç bir kez: `dotnet tool install --global dotnet-ef`):

```bash
dotnet ef migrations add Ilk --project Projects/backend/USBS/Modules/Stok/USBS.Modules.Stok --output-dir Infrastructure/Migrations
```

Üretilen `<M>DbContextDesignTimeFactory` çalışma zamanıyla aynı konvansiyonları kullanır (Npgsql, snake_case, modül
şemasında `__ef_migrations_history`); bağlantı dizesi `OZFW_DESIGN_CONNECTION`'dan okunur, migration almak için veritabanı
gerekmez. Migration'ları modülün `InitializeAsync`'i (`MigrateModuleAsync`) uygular (`Database:MigrateOnStartup=false`
ile kapatılır). Konvansiyonlar justERP'yle aynıdır: `timestamptz` (`DateTimeOffset`), `created_at`/`updated_at`/`is_deleted`,
Guid v7, ve PostgreSQL'de her satırın `xmin`'i iyimser kilit belirtecidir (eşzamanlı değişiklikte `409`). Numara serileri
modül şemasındaki `number_series` tablosundadır. Testlerde `IModuleDatabaseProvider` kaydedilerek tüm modüller EF
InMemory'ye alınır (bkz. `USBS.Modules.Stok.Tests/StokModuleTests.cs`).

**Aşama 2a'da üretilmiş modülleri yükseltme:** csproj scaffold olduğu için yenilenmez; modül csproj'una
`<PackageReference Include="Microsoft.EntityFrameworkCore.Design" PrivateAssets="all" />` ve
`<Import Project="Dependencies.g.props" Condition="Exists('Dependencies.g.props')" />` satırlarını ekleyin.

Şimdilik üretilmeyenler: `ApplyQuery` filtre ucu, istemciden gelen sürümle iyimser kilit (DTO'da `xmin`), numara serisinde
şube kapsamı, classic-usbs için
konvansiyon profili (`timestamptz`, denetim kolonu adları).

## Üretilen ön yüz (react-prime)

Modelde `frontend: react-prime` (ya da `--frontend react-prime`) varsa aynı komut ön yüzü de üretir. Yığın justERP'ninkiyle
aynıdır: React 19, Vite, TypeScript (strict), TanStack Router (dosya tabanlı) + Query, PrimeReact + PrimeFlex.

```bash
dotnet run --project Frameworks/OzFw/OzFw.CodeGenerator/OzFw.ScribanCodeGen -- --model samples/modular/stok.yaml
cd Projects/frontend/USBS && npm install && npm run dev     # http://localhost:5180, /api → OZFW_API (varsayılan :5000)
npm test && npm run build                                   # vitest; vite build + tsc
```

| Yer (`Projects/frontend/<namespace>/`) | Üretim | İçerik |
|---|---|---|
| `package.json`, `vite.config.ts`, `tsconfig*.json`, `index.html`, `src/main.tsx`, `src/ayarlar.ts`, `src/styles.css`, `src/routes/__root.tsx`, `src/routes/index.tsx` | bir kez (size ait) | Uygulama iskeleti; ilk modülle oluşur. `ayarlar.ts`: API adresi, token, izinler |
| `src/ozfw/*.gen.ts(x)` | her üretimde | Ortak çalışma zamanı: `ApiResponse` zarfı ve `ApiHatasi`, sayfalı/sıralı liste, lookup önbelleği, alan bileşenleri, `TanimSayfasi` / `BelgeSayfasi` / `DefterSayfasi` / `ProjeksiyonSayfasi`, bildirimler, menü toplayıcı, Türkçe yerel ayar, test yardımcıları ve testleri |
| `src/moduller/<modül>/api.gen.ts` | her üretimde | DTO / kaydetme tipleri (backend record'larıyla aynı model), durum birleşim tipleri, `kaynak(...)` istemcileri, lookup'lar (`<varlık>Secenekleri`), form → gövde dönüşümleri, projeksiyon istemcileri ve filtre tipleri |
| `src/moduller/<modül>/<Varlık>Sayfasi.gen.tsx` | her üretimde | Alan tanımları (tip, etiket, zorunluluk, uzunluk, ondalık, sıralama anahtarı, lookup) ve kind'a göre sayfa |
| `src/moduller/<modül>/menu.gen.ts`, `sayfalar.gen.test.tsx` | her üretimde | Modül menüsü (okuma izniyle); her sayfanın duman testi |
| `src/routes/<modül>/<route>.tsx` | bir kez (size ait) | Üretilen sayfayı sarar; özelleştirme yeri (`araclar`, `aciklama` ya da tamamen kendi bileşeniniz) |

Sayfalar:

| Kind | Davranış |
|---|---|
| `tanim` | Sunucu tarafı sayfalı + sıralı liste (`ui.list` kolonları), satıra tıklayınca form diyaloğu; yeni / kaydet / sil |
| `belge` | Numara + `ui.list` + durum rozeti kolonları; detay `GET {id}` ile açılır, başlık formu + satır tablosu (satır ekle/sil); yalnızca başlangıç durumunda düzenlenir/silinir; durumu ve izni uyan komut düğmeleri (`POST {id}/{komut}`) |
| `defter` | Liste + yeni kayıt (yalnızca ekleme); kayıt salt okunur açılır, ters çevrilmemişse "Ters kayıt" (`POST {id}/ters-kayit`) |
| projeksiyon | `by` alanlarıyla filtre (ref'ler lookup), salt okunur liste |

Ortak davranış: zorunlu alanlar kaydetmeden önce denetlenir (satırlar dahil); sunucu doğrulama hataları alanın altında ve
bildirimde gösterilir; `ref` alanları lookup (aynı modül `./api.gen`'den, başka modül `@/moduller/<modül>/api.gen`'den;
`dependsOn` modüllerinin de aynı uygulamaya üretilmiş olması gerekir) ve listede hedefin `ui.display`'iyle görünür;
okuma izni yoksa sayfa, yazma izni yoksa düğmeler gizlenir (backend yine denetler); kaydet/komut sonrası modülün tüm
sorguları yenilenir ve olay tabanlı (outbox) güncellemeler için 2,5 sn sonra bir kez daha.

Etiketler Türkçe karakter içeremeyeceği için addan türetilir (`KdvOrani` → "Kdv orani", ref'lerde `Id` atılır);
doğrusu `ui.title`, `ui.item`, `ui.labels` (alan, `Numara`, `Durum`, durum ve komut adları) ve projeksiyonda `title` ile
verilir. Tipler OpenAPI'den değil modelden üretilir: çalışan backend gerekmez ve backend DTO'larıyla aynı kaynaktan gelir.

**Liste filtresi ve giriş:** liste sayfalarında arama kutusu (yazmayı bitirince `?ara=`) ve filtre satırı (referans
alanları lookup, evet/hayır, tarih aralığı, belge durumu) backend filtresine bağlıdır. `/giris` sayfası kullanıcı adı ve
parolayı `ayarlar.girisAdresi`'ne (varsayılan `POST /api/auth/giris`) gönderir; dönen token ve izinler saklanır, menü ve
düğmeler izinlere göre gizlenir, "Çıkış" oturumu kapatır. Geliştirme dışında oturum yoksa giriş sayfasına yönlendirir;
geliştirmede "Geliştirici olarak devam et" `/api/dev/token`'ı kullanır.

Şimdilik üretilmeyenler: sayfalar için ayrıntılı özelleştirme yuvaları (ek kolon, ek alan), kendi API'si olmayan
(classic-usbs) modüller için ön yüz, e2e testleri.

## Topoloji ve host'lar

Modül bir kütüphanedir, host bir dağıtım kararıdır. `ozfw.topology.yaml` çözümün modellerini ve hangi host'un hangi
modülleri taşıdığını söyler; `--topology` tüm modülleri (backend + varsa ön yüz) ve host projelerini tek komutla üretir.

```yaml
# samples/modular/ozfw.topology.yaml
namespace: USBS
models: [organizasyon.yaml, stok.yaml]   # bu dosyaya göreli
hosts:
  - name: Api                            # proje: USBS.Hosts.Api
    port: 5000                           # verilmezse 5000'den sırayla
    modules: [Organizasyon, Stok]
```

```bash
dotnet run --project Frameworks/OzFw/OzFw.CodeGenerator/OzFw.ScribanCodeGen -- --topology samples/modular/ozfw.topology.yaml
dotnet run --project Frameworks/OzFw/OzFw.CodeGenerator/OzFw.ScribanCodeGen -- --topology samples/modular/ozfw.topology.yaml --check   # CI
```

`--root`, `--only` (`host` hedefi dahil), `--frontend`, `--dry-run`, `--check`, `--force`, `--no-sln` her adıma geçer;
tek modele özgü seçenekler (`--pack`, `--module` ...) kullanılamaz.

**Doğrulama:** modül adları tekil; her modül tam bir host'ta; host adları ve portları tekil; tüm modeller aynı kök
namespace'te ve `modular-rest` paketinde; `dependsOn`'daki modül başka host'taysa ona Contracts HTTP istemcisiyle
ulaşılır, başka host'ta yayımlanan olayı tüketmek `transport: rabbitmq` ister (bkz. [Mikroservis
topolojisi](#mikroservis-topolojisi)). Çalışma anında `ModuleRegistry` aynı kuralları (eksik/döngüsel bağımlılık,
yinelenen ad/şema) yeniden denetler.

**Üretilen host** (`modular-host` paketi, `Projects/backend/<Kök>/Hosts/<Kök>.Hosts.<Ad>/`, sln'de `Hosts` klasörü):

| Dosya | Üretim | İçerik |
|---|---|---|
| `Modules.g.cs` | her üretimde | `HostModules.All`: topolojideki modüller (yansıma ile tarama yok) |
| `Modules.g.props` | her üretimde | Modül projelerine referanslar |
| `<proje>.csproj`, `Program.cs` | bir kez (size ait) | OzFw.Modular altyapısı bir kez: hata yönetimi, JWT + izinler, modül başına OpenAPI (`/openapi/<modül>.json`, geliştirmede `/scalar`), `/health`, modüllerin bağımlılık sıralı başlatılması |
| `appsettings.json` | bir kez | `ConnectionStrings:Default`, `Jwt` (üretimde `SecretKey` verilmezse açılışta hata) |
| `appsettings.Development.json`, `Properties/launchSettings.json` | bir kez | Yerel PostgreSQL (`Database=<kök>`), geliştirme anahtarı, `Database:CreateTablesWithoutMigrations=true`, port |

**Basit kimlik (her ortamda):** `AddOzFwConfigurationIdentity` + `POST /api/auth/giris`: kullanıcılar
`Kimlik:Kullanicilar` yapılandırmasından (`KullaniciAdi`, `ParolaOzeti`, `Izinler`); parola özeti `ozfw parola-ozeti
<parola>` ile üretilir (ASP.NET Core Identity biçimi), düz parola yazılmaz. Gerçek bir kimlik modülü bağlanınca kaldırılır.

```json
"Kimlik": { "Kullanicilar": [ { "KullaniciAdi": "ayse", "ParolaOzeti": "AQAAAAIAAYag...", "Izinler": ["stok.tanim.okuma"] } ] }
```

Geliştirmede (yalnızca `Development` ortamı):
- `AddOzFwDevelopmentIdentity()` herkese tüm izinleri (`*`) verir; `POST /api/dev/token` geliştirici JWT'si üretir. Üretilen
  ön yüz token yoksa ya da 401 alırsa bu uçtan alır. Development dışında `MapOzFwDevelopmentToken` hata verir. Kimlik modülü
  bağlanınca kaldırılır (izin sağlayıcısı kaydeden modül, modüllerden önce çağrılan geliştirme kimliğinin yerine geçer).
- `Database:CreateTablesWithoutMigrations=true`: modülün hiç migration'ı yoksa ve şeması boşsa tablolar modelden
  oluşturulur (veritabanı yoksa o da). Şema doluysa dokunulmaz; şema değişikliği için migration gerekir.

Uçtan uca çalıştırma (PostgreSQL'i kendiniz başlatın; bağlantı `appsettings.Development.json`'da ya da
`ConnectionStrings__Default` ortam değişkeniyle):

```bash
dotnet run --project Projects/backend/USBS/Hosts/USBS.Hosts.Api          # http://localhost:5000, /scalar, /health
cd Projects/frontend/USBS && npm install && npm run dev                  # http://localhost:5180 (/api → :5000)
```

### Mikroservis topolojisi

Aynı modüller, kodları değişmeden ayrı host'lara bölünebilir; fark yalnızca topoloji dosyasındadır:

```yaml
# samples/modular/ozfw.topology.mikroservis.yaml
namespace: USBS
models: [organizasyon.yaml, stok.yaml]
transport: rabbitmq          # inprocess (varsayılan) | rabbitmq: olaylar host'lar arasında broker'dan
gateway: { port: 5000 }      # birden çok host varsa varsayılan 5000; host'lar 5001'den sırayla
hosts:
  - { name: OrganizasyonApi, port: 5001, modules: [Organizasyon] }
  - { name: StokApi,         port: 5002, modules: [Stok] }
```

| Üretilen | Nerede | Ne yapar |
|---|---|---|
| Contracts HTTP istemcisi | `Modules/<M>/<Kök>.Modules.<M>.Client/` (yalnızca başka host'tan çağrılan modüller için) | `IExternalReferenceValidator` (ref doğrulaması) ve varsa `I<M>Sorgulari`'nın HTTP uygulaması; `Add<M>Client` adresi `Servisler:<M>`'den okur. İsteklere kısa ömürlü servis token'ı ekler (kullanıcının izni çağıran modülün kendi ucunda zaten denetlenmiştir) |
| Servis uçları | her modülde `Api/<M>ServisController.g.cs` | `api/<m>/_servis/referans/{varlık}/{id}`, `api/<m>/_servis/sorgular/<sorgu>`; yalnızca servis token'ı (`ServiceIdentity.PolicyName`), kullanıcı token'ı 403; OpenAPI'de görünmez, gateway dışarı açmaz. Servis token'ının modül uçlarında hiçbir izni yoktur |
| Host kayıtları | `Modules.g.cs` | `HostModules.Remote` (başka host'taki bağımlılıklar; `ModuleRegistry` bunları var sayar) ve `AddTopology`: istemciler + `transport: rabbitmq` ise `AddOzFwRabbitMq` |
| Gateway | `Hosts/<Kök>.Gateway/` | YARP; `gateway.g.json` (her üretimde): `/api/<modül>/**` ve `/openapi/<modül>.json` → modülün host'u, `/api/auth`, `/api/dev` → ilk host. Ön yüz tek adrese gider: `OZFW_API=http://localhost:5000` |
| Dağıtım | `deploy/docker-compose.yml`, `deploy/Dockerfile` | Host'lar + gateway + PostgreSQL + RabbitMQ; servis adresleri ve küme hedefleri ortam değişkenleriyle. Dışarıya yalnızca gateway açılır (RabbitMQ yönetim arayüzü yalnızca 127.0.0.1) |

**Güvenlik notu:** tüm servisler tek bir JWT imza anahtarını paylaşır (servis token'ı da bununla imzalanır). Referans ve
geliştirme kurulumu için yeterlidir; üretimde asimetrik anahtarlar ve bir gizli bilgi deposu kullanın.

**İstemci dayanıklılığı (1.0.1):** üretilen istemciler `AddOzFwServiceClient` ile kaydedilir (adres, servis token'ı ve
dayanıklılık tek yerde). Varsayılan, `Microsoft.Extensions.Http.Resilience`'ın standart hattıdır: geçici hatalarda
(5xx, 408, 429, bağlantı hatası, zaman aşımı) üstel bekleme ve titreşimle 3 yeniden deneme, deneme başına 10 sn, toplam
30 sn, hata oranı yükselince devre kesici. Yalnızca güvenli yöntemler (GET, HEAD ...) yeniden denenir. Ayarlar
`Servisler:Dayaniklilik` bölümünden ezilir:

```json
"Servisler": {
  "Organizasyon": "http://localhost:5001/",
  "Dayaniklilik": { "Retry": { "MaxRetryAttempts": 5 }, "TotalRequestTimeout": { "Timeout": "00:01:00" } }
}
```

**Olay taşıma (`OzFw.Modular.RabbitMq`):** outbox dağıtıcısı olayı `ozfw.olaylar` topic exchange'ine yayımlar
(yönlendirme anahtarı olay tipinin tam adı, kalıcı mesaj, yayıncı onayı); her host `ozfw.<servis>` kuyruğuna yalnızca
işleyicisi olduğu olay tiplerini bağlar. İşleyici hata verirse mesaj bir kez yeniden denenir, sonra
`ozfw.<servis>.hatali` kuyruğuna düşer. Teslim en az bir kezdir; inbox tekrarları eler. Doğrulama: başka host'ta
yayımlanan bir olayı tüketen modül `transport: rabbitmq` ister.

Yerelde çalıştırma (broker ve veritabanı adresleri ortam değişkeniyle ezilebilir):

```bash
dotnet run --project Frameworks/OzFw/OzFw.CodeGenerator/OzFw.ScribanCodeGen -- --topology samples/modular/ozfw.topology.mikroservis.yaml
dotnet run --project Projects/backend/USBS/Hosts/USBS.Hosts.OrganizasyonApi   # :5001
dotnet run --project Projects/backend/USBS/Hosts/USBS.Hosts.StokApi           # :5002 (Servisler:Organizasyon → :5001)
dotnet run --project Projects/backend/USBS/Hosts/USBS.Gateway                 # :5000
# ya da hepsi konteynerde, repo kökünden:
docker compose -f Projects/backend/USBS/deploy/docker-compose.yml up --build
```

Manifest anahtarı topoloji dosyası başınadır (`#hosts`, `#hosts:mikroservis`): monolit ve mikroservis topolojileri aynı
repoda yan yana üretilebilir.

Şimdilik üretilmeyenler: Kafka taşıması, host başına ayrı
veritabanı (compose'ta host'lar tek veritabanını ayrı şemalarla paylaşır), `ozfw up`.
