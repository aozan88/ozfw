using System.Text.Json.Serialization;

namespace OzFw.ScribanCodeGen.Model
{
    /// <summary>
    /// Kod üreticinin ara modeli. JSON/CSV/DBML/Mermaid okuyucuları bu modele dönüştürür;
    /// ModelNormalizer varsayılanları doldurur ve modeli doğrular. Şema: docs/codegen-model.schema.json
    /// </summary>
    public sealed class CodeGenModel
    {
        /// <summary>Modül adı (PascalCase), ör. "Ornek". Klasör ve namespace adlarında kullanılır.</summary>
        public string Module { get; set; } = "";

        /// <summary>PostgreSQL şeması. Verilmezse modül adının snake_case hali.</summary>
        public string? DbSchema { get; set; }

        /// <summary>Üretilecek C# kodunun kök namespace'i. Verilmezse "USBS".</summary>
        public string? NamespaceRoot { get; set; }

        /// <summary>Şablon paketi: classic-usbs (varsayılan, mevcut USBS düzeni) ya da modular-rest (OzFw.Modular).</summary>
        public string? Pack { get; set; }

        /// <summary>Ön yüz paketi (ör. react-prime). Verilirse backend'le birlikte ön yüz de üretilir. --frontend ile geçersiz kılınır.</summary>
        public string? Frontend { get; set; }

        /// <summary>Kullanıcıya görünen modül adı, ör. "Stok Yönetimi".</summary>
        public string? DisplayName { get; set; }

        /// <summary>Contracts'ı kullanılan modüller. Modüller arası <c>ref</c> yalnızca bu listedeki modüllere verilebilir.</summary>
        public List<string>? DependsOn { get; set; }

        /// <summary>Modülün izinleri. Kod modül adı olmadan yazılır ("kart.okuma"); tam kod "stok.kart.okuma" olur.</summary>
        public List<PermissionModel>? Permissions { get; set; }

        /// <summary>Tüketilen entegrasyon olayları (inbox ile idempotent işleyici iskeleti üretilir).</summary>
        public List<ConsumeModel>? Consumes { get; set; }

        /// <summary>Contracts'a çıkan salt okuma sorguları (diğer modüller bu arayüzü kullanır).</summary>
        public List<QueryModel>? Queries { get; set; }

        public List<EntityModel> Entities { get; set; } = new();
    }

    public sealed class ConsumeModel
    {
        /// <summary>"MalzemeFisiOnaylandi" (bu modülün olayı) ya da "Irsaliye.IrsaliyeOnaylandi" (dependsOn'daki modülün).</summary>
        public string Event { get; set; } = "";

        /// <summary>İşleyici sınıf adı (PascalCase).</summary>
        public string Handler { get; set; } = "";
    }

    public sealed class QueryModel
    {
        /// <summary>Sorgu adı (PascalCase), ör. "StokBakiyesi" → Task&lt;decimal&gt; StokBakiyesiAsync(...).</summary>
        public string Name { get; set; } = "";

        public List<QueryParameterModel> Parameters { get; set; } = new();

        /// <summary>Dönüş tipi (string, decimal, bool, Guid ... ; '?' ile nullable).</summary>
        public string Returns { get; set; } = "";
    }

    public sealed class QueryParameterModel
    {
        public string Name { get; set; } = "";
        public string Type { get; set; } = "";
    }

    public sealed class NumberingModel
    {
        /// <summary>Seri öneki, ör. "MF" → MF2026000001.</summary>
        public string Series { get; set; } = "";

        /// <summary>Numara her yıl baştan başlar (varsayılan true). Yıl dateField'dan, yoksa kayıt anından alınır.</summary>
        public bool? Yearly { get; set; }

        /// <summary>Sıra hanesi (varsayılan 6).</summary>
        public int? Digits { get; set; }

        /// <summary>Yılı veren tarih alanı (DateOnly/DateTime).</summary>
        public string? DateField { get; set; }
    }

    public sealed class ProjectionModel
    {
        /// <summary>Projeksiyon varlığı adı, ör. "StokBakiye".</summary>
        public string Name { get; set; } = "";

        public string? Table { get; set; }
        public string? DbSetName { get; set; }
        public string? Route { get; set; }

        /// <summary>Ön yüz sayfa/menü başlığı (react-prime). Verilmezse addan türetilir.</summary>
        public string? Title { get; set; }

        /// <summary>Gruplama alanları (defterin alanları).</summary>
        public List<string> By { get; set; } = new();

        /// <summary>Toplanan decimal alanlar (defterin alanları).</summary>
        public List<string> Sum { get; set; } = new();
    }

    public sealed class PermissionModel
    {
        public string Code { get; set; } = "";
        public string? DisplayName { get; set; }
    }

    /// <summary>Aggregate türü: ne üretileceğini belirler.</summary>
    public static class EntityKinds
    {
        /// <summary>Tanım tablosu: tam CRUD.</summary>
        public const string Tanim = "tanim";

        /// <summary>Belge: başlık + satır, durum makinesi, komutlar (onayla, iptal...), olay yayını.</summary>
        public const string Belge = "belge";

        /// <summary>Defter: yalnızca ekleme (append-only); güncelleme/silme ucu üretilmez.</summary>
        public const string Defter = "defter";

        public static readonly IReadOnlyList<string> All = new[] { Tanim, Belge, Defter };
    }

    public sealed class CommandModel
    {
        /// <summary>Komut adı (PascalCase), ör. "Onayla". Uç: POST .../{id}/onayla</summary>
        public string Name { get; set; } = "";

        /// <summary>Komutun çalışabileceği durumlar.</summary>
        public List<string> From { get; set; } = new();

        /// <summary>Komut sonrası durum.</summary>
        public string To { get; set; } = "";

        /// <summary>Gereken izin (modül izinlerinden). Verilmezse aggregate'in yazma izni.</summary>
        public string? Permission { get; set; }

        /// <summary>Komut başarılı olunca outbox'a yazılan entegrasyon olayı (Contracts'ta üretilir).</summary>
        public string? Raises { get; set; }

        public string? Description { get; set; }
    }

    public sealed class UiModel
    {
        /// <summary>Lookup/AutoComplete'te görünen alan.</summary>
        public string? Display { get; set; }

        /// <summary>Liste ekranındaki kolonlar.</summary>
        public List<string>? List { get; set; }

        /// <summary>Sayfa ve menü başlığı (çoğul), ör. "Malzeme fişleri". Verilmezse addan türetilir.</summary>
        public string? Title { get; set; }

        /// <summary>Tek kaydın adı, ör. "Malzeme fişi" ("Yeni malzeme fişi"). Verilmezse addan türetilir.</summary>
        public string? Item { get; set; }

        /// <summary>Alan etiketleri (alan adı → etiket), ör. { kdvOrani: "KDV oranı" }. Verilmeyenler addan türetilir.</summary>
        public Dictionary<string, string>? Labels { get; set; }
    }

    public sealed class EntityModel
    {
        /// <summary>Entity sınıf adı (PascalCase).</summary>
        public string Name { get; set; } = "";

        /// <summary>Tablo adı. Verilmezse Name'in snake_case hali.</summary>
        public string? Table { get; set; }

        /// <summary>DbContext'teki DbSet adı. Verilmezse Name + "s".</summary>
        public string? DbSetName { get; set; }

        public string? Description { get; set; }

        /// <summary>tanim (varsayılan), belge, defter. Bkz. <see cref="EntityKinds"/>.</summary>
        public string? Kind { get; set; }

        /// <summary>REST kaynak adı (modular-rest), ör. "birimler". Verilmezse DbSetName'in kebab-case hali.</summary>
        public string? Route { get; set; }

        /// <summary>Tekil olması gereken alanlar: "Kod" ya da bileşik "DepoId+Kod". Silinmiş kayıtlar sayılmaz.</summary>
        public List<string>? Unique { get; set; }

        /// <summary>Okuma (GET) uçlarının izni (modül izinlerinden).</summary>
        public string? ReadPermission { get; set; }

        /// <summary>Yazma (POST/PUT/DELETE) uçlarının izni.</summary>
        public string? WritePermission { get; set; }

        /// <summary>Yalnızca belge: satır varlığı. Başlığa FK'sı ve sıra numarası otomatik eklenir.</summary>
        public EntityModel? Lines { get; set; }

        /// <summary>Yalnızca belge: durumlar. İlk durum başlangıç durumudur; belge yalnızca bu durumda düzenlenir/silinir.</summary>
        public List<string>? States { get; set; }

        /// <summary>Yalnızca belge: durum geçişi yapan komutlar.</summary>
        public List<CommandModel>? Commands { get; set; }

        public UiModel? Ui { get; set; }

        /// <summary>Yalnızca belge: numara serisi. Başlığa "Numara" alanı eklenir, oluştururken atanır.</summary>
        public NumberingModel? Numbering { get; set; }

        /// <summary>Yalnızca defter: her eklemede güncellenen bakiye/özet tabloları.</summary>
        public List<ProjectionModel>? Projections { get; set; }

        /// <summary>
        /// Entity'ye özgü alanlar. BaseEntity alanları (Id, OlusturanKisi, OlusturulmaTarihi, DegistirenKisi,
        /// DegistirilmeTarihi, Versiyon, Durum, LanguageTag) her entity'ye otomatik eklenir, burada tanımlanmaz.
        /// </summary>
        public List<FieldModel> Fields { get; set; } = new();

        public List<RelationModel> Relations { get; set; } = new();
    }

    public sealed class FieldModel
    {
        /// <summary>Property adı (PascalCase).</summary>
        public string Name { get; set; } = "";

        /// <summary>
        /// Tip: string, int, long, short, decimal, double, bool, Guid, DateTime, DateOnly, Geometry, byte[], enum:EnumAdi.
        /// SQL/diyagram takma adları da kabul edilir (varchar(100), uuid, numeric(18,2), timestamp, bytea ...).
        /// </summary>
        public string Type { get; set; } = "";

        public bool Nullable { get; set; }
        public int? MaxLength { get; set; }
        public int? Precision { get; set; }
        public int? Scale { get; set; }

        /// <summary>Kolon adı. Verilmezse Name'in snake_case hali.</summary>
        public string? Column { get; set; }

        /// <summary>DTO tarafındaki ad farklıysa (entity'de [DtoField] üretilir).</summary>
        public string? DtoName { get; set; }

        /// <summary>
        /// Referans: "Birim" (aynı modül → ilişki/FK) ya da "Organizasyon.Depo" (başka modül → FK üretilmez, yalnızca
        /// Guid alanı ve doğrulama kancası; modül dependsOn'da olmalı). Tip verilmezse Guid olur.
        /// </summary>
        public string? Ref { get; set; }

        public string? Description { get; set; }
    }

    public sealed class RelationModel
    {
        /// <summary>Navigation property adı. Verilmezse FkField'dan "Id" soneki atılarak türetilir.</summary>
        public string? Name { get; set; }

        /// <summary>Hedef entity adı.</summary>
        public string Target { get; set; } = "";

        /// <summary>Bu entity'deki FK alanı (Guid). Modelde yoksa otomatik eklenir. Verilmezse Target + "Id".</summary>
        public string? FkField { get; set; }

        /// <summary>
        /// Zorunlu ilişki mi? FK alanı modelde tanımlıysa onun Nullable değerinden türetilir;
        /// açıkça verilip FK alanıyla çelişirse doğrulama hatası olur.
        /// </summary>
        public bool? Required { get; set; }

        /// <summary>restrict (varsayılan), cascade, setnull, noaction</summary>
        public string? OnDelete { get; set; }
    }

    public static class OnDeleteActions
    {
        public const string Restrict = "restrict";
        public const string Cascade = "cascade";
        public const string SetNull = "setnull";
        public const string NoAction = "noaction";

        public static string? Normalize(string? value) =>
            value?.Trim().ToLowerInvariant().Replace(" ", "").Replace("_", "") switch
            {
                null or "" => Restrict,
                "restrict" => Restrict,
                "cascade" => Cascade,
                "setnull" => SetNull,
                "noaction" => NoAction,
                _ => null
            };

        public static string ToSql(string action) => action switch
        {
            Cascade => "CASCADE",
            SetNull => "SET NULL",
            NoAction => "NO ACTION",
            _ => "RESTRICT"
        };
    }

    /// <summary>Her entity'ye BaseEntity'den gelen alanlar (USBS.Common.Domain.BaseEntity ile aynı).</summary>
    public static class BaseEntityFields
    {
        public sealed record BaseColumn(string Name, string Column, string SqlType, bool Nullable, string? Default);

        public static readonly IReadOnlyList<BaseColumn> All = new[]
        {
            new BaseColumn("Id", "id", "uuid", false, null),
            new BaseColumn("OlusturanKisi", "olusturan_kisi", "text", true, null),
            new BaseColumn("OlusturulmaTarihi", "olusturulma_tarihi", "timestamp", false, null),
            new BaseColumn("DegistirenKisi", "degistiren_kisi", "text", true, null),
            new BaseColumn("DegistirilmeTarihi", "degistirilme_tarihi", "timestamp", false, null),
            new BaseColumn("Versiyon", "versiyon", "integer", false, "0"),
            new BaseColumn("Durum", "durum", "integer", false, "1"),
            new BaseColumn("LanguageTag", "language_tag", "text", true, null),
        };

        /// <summary>Ad PascalCase ya da snake_case verilebilir.</summary>
        public static bool IsBase(string name) =>
            All.Any(b => string.Equals(b.Name, name, StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(b.Column, name, StringComparison.OrdinalIgnoreCase));
    }
}
