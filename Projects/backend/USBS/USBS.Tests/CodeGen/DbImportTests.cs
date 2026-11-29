using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Npgsql;
using OzFw.ScribanCodeGen.Cli;
using OzFw.ScribanCodeGen.Code;
using OzFw.ScribanCodeGen.Import;
using OzFw.ScribanCodeGen.Model;
using OzFw.ScribanCodeGen.Readers;

namespace USBS.Tests.CodeGen;

/// <summary>import --from-db: katalog → kind tahmini → taslak YAML (Aşama 3).</summary>
public class DbImportTests
{
    private static readonly string RepoRoot = FindRepoRoot();
    private static readonly ModelRules Modular = PackCatalog.Load("modular-rest").ToModelRules();
    private static readonly ImportOptions ModularOptions = new() { Rules = Modular, PackName = "modular-rest", CodeFirst = true };

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "samples", "modular")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("Repo kökü bulunamadı");
    }

    // --- Katalog kurucuları ---

    private static DbColumn C(string name, string type, bool nullable = false, string? comment = null) => new(name, type, nullable, Comment: comment);

    private static DbColumn[] Base(params DbColumn[] columns) =>
    [
        C("id", "uuid"), C("created_at", "timestamp with time zone"), C("created_by", "character varying(100)", true),
        C("updated_at", "timestamp with time zone", true), C("updated_by", "character varying(100)", true), C("is_deleted", "boolean"),
        .. columns
    ];

    private static DbForeignKey Fk(string column, string schema, string table, string onDelete = "restrict") =>
        new($"fk_{table}_{column}", [column], schema, table, ["id"], onDelete);

    private static DbUniqueKey Uq(params string[] columns) => new($"ix_{string.Join("_", columns)}", columns, "(is_deleted = false)");

    private static DbTable T(string schema, string name, DbColumn[] columns, DbForeignKey[]? fks = null, DbUniqueKey[]? uniques = null,
        string[]? pk = null, string? comment = null) =>
        new(schema, name, columns, pk ?? ["id"], fks ?? [], uniques ?? [], comment);

    /// <summary>OzFw'nin Stok + Organizasyon için ürettiği şemanın karşılığı.</summary>
    private static DbCatalog OzFwCatalog() => new(
    [
        T("organizasyon", "depo", Base(C("kod", "character varying(20)"), C("ad", "character varying(100)"), C("aktif", "boolean")), uniques: [Uq("kod")]),
        T("organizasyon", "number_series", [C("id", "uuid"), C("series", "character varying(20)")]),
        T("stok", "birim", Base(C("kod", "character varying(20)"), C("ad", "character varying(100)"), C("aktif", "boolean")), uniques: [Uq("kod")],
            comment: "Ölçü birimi"),
        T("stok", "stok_karti", Base(C("kod", "character varying(30)"), C("ad", "character varying(200)"), C("birim_id", "uuid"),
            C("kdv_orani", "numeric(5,2)"), C("aciklama", "character varying(500)", true)), [Fk("birim_id", "stok", "birim")], [Uq("kod")]),
        T("stok", "malzeme_fisi", Base(C("tarih", "date"), C("depo_id", "uuid"), C("aciklama", "character varying(500)", true),
            C("numara", "character varying(40)"), C("durum", "character varying(50)")), uniques: [new DbUniqueKey("ix_numara", ["numara"])]),
        T("stok", "malzeme_fisi_satiri", [C("id", "uuid"), C("malzeme_fisi_id", "uuid"), C("sira", "integer"), C("stok_karti_id", "uuid"),
                C("miktar", "numeric(18,4)"), C("birim_id", "uuid")],
            [Fk("malzeme_fisi_id", "stok", "malzeme_fisi", "cascade"), Fk("stok_karti_id", "stok", "stok_karti"), Fk("birim_id", "stok", "birim")],
            [new DbUniqueKey("ix_fis_sira", ["malzeme_fisi_id", "sira"])]),
        T("stok", "stok_hareket", Base(C("tarih", "date"), C("stok_karti_id", "uuid"), C("depo_id", "uuid"), C("miktar", "numeric(18,4)"),
                C("kaynak_belge_id", "uuid", true), C("aciklama", "character varying(200)", true), C("ters_kaydi_id", "uuid", true)),
            [Fk("stok_karti_id", "stok", "stok_karti"), Fk("ters_kaydi_id", "stok", "stok_hareket")],
            [new DbUniqueKey("ix_ters", ["ters_kaydi_id"], "(ters_kaydi_id IS NOT NULL)")]),
        T("stok", "stok_bakiye", [C("id", "uuid"), C("stok_karti_id", "uuid"), C("depo_id", "uuid"), C("miktar", "numeric(18,4)")],
            uniques: [new DbUniqueKey("ix_bakiye", ["stok_karti_id", "depo_id"])]),
        T("stok", "outbox_messages", [C("id", "uuid"), C("type", "text")]),
        T("stok", "__ef_migrations_history", [C("migration_id", "character varying(150)")], pk: ["migration_id"]),
    ]);

    private static ImportedModule Stok(DbCatalog? catalog = null, ImportOptions? options = null) =>
        DbModelImporter.Import(catalog ?? OzFwCatalog(), (options ?? ModularOptions) with { Schemas = ["stok"] }).Single();

    private static CodeGenModel RoundTrip(ImportedModule module, ModelRules? rules = null) =>
        ModelNormalizer.Normalize(new YamlModelReader().Read(DraftYamlWriter.Write(module, "test")), rules ?? Modular);

    private static string Notes(ImportedModule module, string entity) => string.Join("\n", module.EntityNotes.GetValueOrDefault(entity) ?? []);

    // --- Kind tahmini ve yapı ---

    [Fact]
    public void Satir_tablosu_belge_ters_kayit_defter_alt_kume_projeksiyon_olarak_tahmin_edilir()
    {
        var stok = Stok();
        var model = stok.Model;
        EntityModel E(string name) => model.Entities.Single(e => e.Name == name);

        Assert.Equal("Stok", model.Module);
        Assert.Null(model.DbSchema);
        Assert.Equal(["Birim", "MalzemeFisi", "StokHareket", "StokKarti"], model.Entities.Select(e => e.Name).Order(StringComparer.Ordinal));
        Assert.Contains("outbox_messages", string.Join(" ", stok.Notes));

        var fis = E("MalzemeFisi");
        Assert.Equal(EntityKinds.Belge, fis.Kind);
        Assert.Equal("MalzemeFisiSatiri", fis.Lines!.Name);
        Assert.Equal(["StokKartiId", "Miktar", "BirimId"], fis.Lines.Fields.Select(f => f.Name));      // başlık FK'sı ve sira üretilir
        Assert.Null(fis.Lines.Unique);
        Assert.Equal("MF", fis.Numbering!.Series);
        Assert.Equal("Tarih", fis.Numbering.DateField);
        Assert.DoesNotContain(fis.Fields, f => f.Name == "Numara");
        Assert.Null(fis.Unique);
        Assert.Contains("TODO: durumlar ve komutlar", Notes(stok, "MalzemeFisi"));
        Assert.StartsWith("kind: belge", stok.EntityNotes["MalzemeFisi"][0]);       // gerekçe kolon notlarından önce
        Assert.Contains("'durum' kolonu", Notes(stok, "MalzemeFisi"));

        var hareket = E("StokHareket");
        Assert.Equal(EntityKinds.Defter, hareket.Kind);
        Assert.DoesNotContain(hareket.Fields, f => f.Name == "TersKaydiId");
        var bakiye = Assert.Single(hareket.Projections!);
        Assert.Equal("StokBakiye", bakiye.Name);
        Assert.Equal(["StokKartiId", "DepoId"], bakiye.By);
        Assert.Equal(["Miktar"], bakiye.Sum);

        // Taban kolonları alınmaz; aynı modül FK'sı ref, FK'sız başka şema adı eşleşmesi modüller arası ref olur
        Assert.Equal(["Kod", "Ad", "BirimId", "KdvOrani", "Aciklama"], E("StokKarti").Fields.Select(f => f.Name));
        Assert.Equal("Birim", E("StokKarti").Fields.Single(f => f.Name == "BirimId").Ref);
        Assert.Equal("Organizasyon.Depo", fis.Fields.Single(f => f.Name == "DepoId").Ref);
        Assert.Equal(["Organizasyon"], model.DependsOn);
        Assert.Null(hareket.Fields.Single(f => f.Name == "KaynakBelgeId").Ref);
        Assert.Equal(["Kod"], E("Birim").Unique);
        Assert.Equal("Ad", E("Birim").Ui!.Display);
        Assert.Equal("Ölçü birimi", E("Birim").Description);
        Assert.Equal(0, stok.WarningCount);
    }

    [Fact]
    public void Taslak_yaml_okuyucudan_gecer_ve_kod_uretilir()
    {
        var stok = Stok();
        var yaml = DraftYamlWriter.Write(stok, "test");

        Assert.Contains("module: Stok", yaml);
        Assert.Contains("dependsOn: [Organizasyon]", yaml);
        Assert.Contains("numbering: { series: MF, dateField: tarih }", yaml);
        Assert.Contains("      stokKartiId: ref(StokKarti)!", yaml);
        Assert.Contains("      kdvOrani: decimal(5,2)!", yaml);
        Assert.Contains("      - StokBakiye: { by: [stokKartiId, depoId], sum: [miktar] }", yaml);
        Assert.Contains("  # kind: belge", yaml);

        var model = RoundTrip(stok);
        var files = CSharpLayerGenerator.Generate(PackCatalog.Load("modular-rest"), model);
        Assert.Contains(files, f => f.RelativePath.EndsWith("MalzemeFisiConfiguration.g.cs", StringComparison.Ordinal));
        Assert.Contains(files, f => f.RelativePath.EndsWith("StokReferenceValidator.g.cs", StringComparison.Ordinal));
    }

    [Fact]
    public void Eski_sema_icin_uyarilar_ve_kayipsiz_esleme()
    {
        var catalog = new DbCatalog(
        [
            T("organizasyon", "depo", Base(C("kod", "character varying(20)"))),
            T("satis", "musteri", [C("id", "uuid"), C("KOD", "character varying(20)"), C("unvan", "character varying(200)", comment: "Ticari \"unvan\""),
                    C("vergi_no", "character(10)", true), C("ayarlar", "jsonb", true), C("kayit_zamani", "timestamp without time zone")],
                uniques: [new DbUniqueKey("ux_kod", ["KOD"]), new DbUniqueKey("ux_unvan", [], HasExpression: true),
                          new DbUniqueKey("ux_vergi", ["vergi_no"], "(vergi_no IS NOT NULL)")]),
            T("satis", "siparis", [C("id", "uuid"), C("numara", "character varying(40)"), C("tarih", "date"), C("musteri_id", "uuid"),
                    C("depo_id", "uuid"), new DbColumn("tip", "satis.siparis_tipi", false, IsEnum: true)],
                [Fk("musteri_id", "satis", "musteri", "noaction"), Fk("depo_id", "organizasyon", "depo")]),
            T("satis", "siparis_kalemi", [C("id", "uuid"), C("siparis_id", "uuid"), C("urun_kodu", "character varying(30)"), C("fiyat", "money", true)],
                [Fk("siparis_id", "satis", "siparis", "cascade")]),
            T("satis", "kur", [C("para_birimi", "character(3)"), C("tarih", "date"), C("oran", "numeric(18,6)")], pk: ["para_birimi", "tarih"]),
            T("satis", "etiket", [new DbColumn("id", "integer", false, Identity: true), C("ad", "text"), C("ust_id", "integer", true)],
                [new DbForeignKey("fk_ust", ["ust_id"], "satis", "etiket", ["id"])]),
        ]);

        var satis = DbModelImporter.Import(catalog, ModularOptions with { Schemas = ["satis"] }).Single();
        var model = satis.Model;
        EntityModel E(string name) => model.Entities.Single(e => e.Name == name);

        var musteri = E("Musteri");
        var kod = musteri.Fields.Single(f => f.Name == "Kod");
        Assert.Equal("KOD", kod.Column);
        Assert.Equal(["Kod", "VergiNo"], musteri.Unique);
        Assert.Equal("Unvan", musteri.Ui!.Display);
        Assert.Equal("Ticari \"unvan\"", musteri.Fields.Single(f => f.Name == "Unvan").Description);
        var notes = Notes(satis, "Musteri");
        Assert.Contains("ifadeli tekil index 'ux_unvan'", notes);
        Assert.Contains("koşulu '(vergi_no IS NOT NULL)'", notes);
        Assert.Contains("'jsonb'", notes);
        Assert.Contains("sabit uzunluklu", notes);
        Assert.Contains("timestamp with time zone", notes);
        Assert.Contains("Taban kolonları tabloda yok: created_at", notes);

        var siparis = E("Siparis");
        Assert.Equal(EntityKinds.Belge, siparis.Kind);
        Assert.Equal("SiparisKalemi", siparis.Lines!.Name);
        Assert.Equal("SIP", siparis.Numbering!.Series);
        Assert.Equal(OnDeleteActions.NoAction, siparis.Relations.Single(r => r.FkField == "MusteriId").OnDelete);
        Assert.Equal("Organizasyon.Depo", siparis.Fields.Single(f => f.Name == "DepoId").Ref);
        Assert.Contains("migration bu FK'yı kaldırır", Notes(satis, "Siparis"));
        Assert.Contains("PostgreSQL enum", Notes(satis, "Siparis"));
        Assert.Contains("'sira' kolonu yok", Notes(satis, "SiparisKalemi"));
        Assert.Contains("money", Notes(satis, "SiparisKalemi"));

        Assert.Equal(["ParaBirimi+Tarih"], E("Kur").Unique);
        Assert.Contains("birincil anahtar (para_birimi, tarih)", Notes(satis, "Kur"));
        Assert.Contains("birincil anahtar 'id' integer", Notes(satis, "Etiket"));
        Assert.Contains("uuid 'id' anahtarına gitmiyor", Notes(satis, "Etiket"));
        Assert.Null(E("Etiket").Fields.Single(f => f.Name == "UstId").Ref);

        // Uyarılı taslak da okuyucudan ve doğrulamadan geçer (kolon adı, açıklama, onDelete eşleme yazımıyla)
        var yaml = DraftYamlWriter.Write(satis, "test");
        Assert.Contains("kod: { type: string, maxLength: 20, required: true, column: KOD }", yaml);
        Assert.Contains("musteriId: { ref: Musteri, required: true, onDelete: noaction }", yaml);
        var roundTrip = RoundTrip(satis);
        Assert.Equal("KOD", roundTrip.Entities.Single(e => e.Name == "Musteri").Fields.Single(f => f.Name == "Kod").Column);
        Assert.Equal(OnDeleteActions.NoAction, roundTrip.Entities.Single(e => e.Name == "Siparis").Relations.Single(r => r.FkField == "MusteriId").OnDelete);
    }

    [Fact]
    public void Hareket_adi_ve_tarih_kolonu_defter_tahmini_verir()
    {
        var catalog = new DbCatalog(
        [
            T("kasa", "kasa_hareketi", Base(C("tarih", "date"), C("tutar", "numeric(18,2)"))),
            T("kasa", "hareket_tipi", Base(C("ad", "character varying(50)"))),
        ]);

        var kasa = DbModelImporter.Import(catalog, ModularOptions).Single();
        Assert.Equal(EntityKinds.Defter, kasa.Model.Entities.Single(e => e.Name == "KasaHareketi").Kind);
        Assert.Contains("(tahmin)", Notes(kasa, "KasaHareketi"));
        Assert.Null(kasa.Model.Entities.Single(e => e.Name == "HareketTipi").Kind);   // tarih kolonu yok
    }

    [Fact]
    public void Classic_paket_yalnizca_tanim_ve_kendi_taban_kolonlariyla_calisir()
    {
        var classic = PackCatalog.Load("classic-usbs");
        var options = new ImportOptions { Rules = classic.ToModelRules(), PackName = classic.Name, CodeFirst = false };
        var catalog = new DbCatalog(
        [
            T("organizasyon", "depo", [C("id", "uuid"), C("kod", "text")]),
            T("ornek", "fis", [C("id", "uuid"), C("olusturan_kisi", "text", true), C("versiyon", "integer"), C("tarih", "timestamp without time zone"),
                C("depo_id", "uuid")], [Fk("depo_id", "organizasyon", "depo")]),
            T("ornek", "fis_satiri", [C("id", "uuid"), C("fis_id", "uuid"), C("miktar", "numeric(18,2)")], [Fk("fis_id", "ornek", "fis")]),
        ]);

        var ornek = DbModelImporter.Import(catalog, options with { Schemas = ["ornek"] }).Single();
        Assert.All(ornek.Model.Entities, e => Assert.Null(e.Kind));
        var fis = ornek.Model.Entities.Single(e => e.Name == "Fis");
        Assert.Equal(["Tarih", "DepoId"], fis.Fields.Select(f => f.Name));
        Assert.Null(fis.Fields.Single(f => f.Name == "DepoId").Ref);
        Assert.Contains("modüller arası ref desteklemiyor", Notes(ornek, "Fis"));
        Assert.DoesNotContain("timestamp", Notes(ornek, "Fis"));     // DB-first pakette timestamp beklenen tiptir
        Assert.Equal("Fis", ornek.Model.Entities.Single(e => e.Name == "FisSatiri").Fields.Single(f => f.Name == "FisId").Ref);
        RoundTrip(ornek, classic.ToModelRules());
    }

    [Theory]
    [InlineData("character varying(100)", "string", 100, null, null, false)]
    [InlineData("character varying", "string", null, null, null, false)]
    [InlineData("text", "string", null, null, null, false)]
    [InlineData("uuid", "Guid", null, null, null, false)]
    [InlineData("integer", "int", null, null, null, false)]
    [InlineData("bigint", "long", null, null, null, false)]
    [InlineData("smallint", "short", null, null, null, false)]
    [InlineData("numeric(18,4)", "decimal", null, 18, 4, false)]
    [InlineData("numeric(10)", "decimal", null, 10, 0, false)]
    [InlineData("numeric", "decimal", null, null, null, false)]
    [InlineData("double precision", "double", null, null, null, false)]
    [InlineData("boolean", "bool", null, null, null, false)]
    [InlineData("timestamp with time zone", "DateTime", null, null, null, false)]
    [InlineData("timestamp(3) with time zone", "DateTime", null, null, null, false)]
    [InlineData("timestamp without time zone", "DateTime", null, null, null, true)]
    [InlineData("date", "DateOnly", null, null, null, false)]
    [InlineData("bytea", "byte[]", null, null, null, false)]
    [InlineData("geometry(Point,4326)", "Geometry", null, null, null, false)]
    [InlineData("character(3)", "string", 3, null, null, true)]
    [InlineData("real", "double", null, null, null, true)]
    [InlineData("jsonb", "string", null, null, null, true)]
    [InlineData("time without time zone", "string", null, null, null, true)]
    [InlineData("integer[]", "string", null, null, null, true)]
    public void Postgresql_tipleri_model_tiplerine_eslenir(string dataType, string type, int? maxLength, int? precision, int? scale, bool warns)
    {
        var mapped = DbModelImporter.MapType(new DbColumn("x", dataType, false), codeFirst: true);

        Assert.Equal(type, mapped.Type);
        Assert.Equal(maxLength, mapped.MaxLength);
        Assert.Equal(precision, mapped.Precision);
        Assert.Equal(scale, mapped.Scale);
        Assert.Equal(warns, mapped.Warning != null);
    }

    [Fact]
    public void Bilinmeyen_sema_hata_verir()
    {
        var ex = Assert.Throws<ImportException>(() => DbModelImporter.Import(OzFwCatalog(), ModularOptions with { Schemas = ["yok"] }));
        Assert.Contains("yok", ex.Message);
        Assert.Contains("organizasyon, stok", ex.Message);
    }

    // --- CLI ---

    [Fact]
    public void Import_komutu_taslak_yazar_var_olanin_uzerine_yazmaz()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ozfw-import-" + Guid.NewGuid().ToString("N"));
        try
        {
            string[] args = ["import", "--from-db", "Host=localhost;Database=erp;Password=gizli", "--out", dir];
            int Run(out string stdout, out string stderr, params string[] extra)
            {
                var (o, e) = (new StringWriter(), new StringWriter());
                var code = ImportCli.Run([.. args[1..], .. extra], o, e, _ => OzFwCatalog());
                (stdout, stderr) = (o.ToString(), e.ToString());
                return code;
            }

            Assert.Equal(CodeGenCli.Ok, Run(out var output, out var error));
            Assert.Contains("localhost/erp", output);
            Assert.DoesNotContain("gizli", output + error + File.ReadAllText(Path.Combine(dir, "stok.yaml")));
            Assert.Contains("[yeni]", output);
            Assert.Contains("4 aggregate (1 belge, 1 defter, 2 tanim)", output);
            Assert.True(File.Exists(Path.Combine(dir, "organizasyon.yaml")));
            Assert.Equal("", error);

            File.WriteAllText(Path.Combine(dir, "stok.yaml"), "# elle düzenlendi");
            Assert.Equal(CodeGenCli.Ok, Run(out output, out error, "--schemas", "stok"));
            Assert.Contains("atlandı: dosya var", output);
            Assert.Equal("# elle düzenlendi", File.ReadAllText(Path.Combine(dir, "stok.yaml")));

            Assert.Equal(CodeGenCli.Ok, Run(out output, out _, "--schemas", "stok", "--force"));
            Assert.Contains("[güncellendi]", output);

            // Üretilen taslak doğrudan --model olarak verilebilir (dry-run)
            var gen = new StringWriter();
            Assert.Equal(CodeGenCli.Ok, CodeGenCli.Run(["--model", Path.Combine(dir, "stok.yaml"), "--root", dir, "--dry-run"], gen, new StringWriter()));
            Assert.Contains("Model: Stok (4 aggregate", gen.ToString());
        }
        finally
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Import_komutu_stdout_ve_ortam_degiskeni_destekler()
    {
        var (output, error) = (new StringWriter(), new StringWriter());
        Assert.Equal(CodeGenCli.Ok, ImportCli.Run(["--from-db", "Host=h;Database=d", "--out", "-", "--schemas", "organizasyon"], output, error, _ => OzFwCatalog()));
        Assert.StartsWith("Veritabanı: h/d", output.ToString());
        Assert.Contains("module: Organizasyon", output.ToString());
        Assert.Contains("[stdout] organizasyon.yaml", error.ToString());

        error = new StringWriter();
        Assert.Equal(CodeGenCli.UsageError, ImportCli.Run(["--from-db", "env:OZFW_TEST_TANIMSIZ_" + Guid.NewGuid().ToString("N")], new StringWriter(), error));
        Assert.Contains("Ortam değişkeni", error.ToString());

        Assert.Equal(CodeGenCli.UsageError, CodeGenCli.Run(["import", "--out", "x"], new StringWriter(), new StringWriter()));
    }

    // --- Gerçek PostgreSQL (isteğe bağlı) ---

    /// <summary>
    /// OZFW_TEST_POSTGRES (veritabanı oluşturma yetkili bağlantı) tanımlıysa çalışır: Organizasyon + Stok modüllerinin EF
    /// şemasını ve elle yazılmış eski tarz bir şemayı geçici bir veritabanına kurar, kataloğu okur ve taslağın
    /// samples/modular/stok.yaml ile alan alan aynı olduğunu doğrular.
    /// </summary>
    [Fact]
    public void Gercek_postgresql_katalogundan_stok_modeli_geri_elde_edilir()
    {
        var server = Environment.GetEnvironmentVariable("OZFW_TEST_POSTGRES");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(server), "OZFW_TEST_POSTGRES tanımlı değil (ör. Host=localhost;Port=5432;Username=postgres;Password=...).");

        var database = "ozfw_import_" + Guid.NewGuid().ToString("N")[..12];
        Execute(server!, $"CREATE DATABASE {database}");
        var connection = new NpgsqlConnectionStringBuilder(server) { Database = database, Pooling = false }.ConnectionString;
        try
        {
            Execute(connection, CreateScript(typeof(USBS.Modules.Organizasyon.OrganizasyonModule).Assembly));
            Execute(connection, CreateScript(typeof(USBS.Modules.Stok.StokModule).Assembly));
            Execute(connection, LegacySql);

            var catalog = PostgresCatalogReader.Read(connection);
            var modules = DbModelImporter.Import(catalog, ModularOptions);
            Assert.Equal(["organizasyon", "satis", "stok"], modules.Select(m => m.Schema));

            // Stok: şemadan geri okunan model, örnek modelle (states/commands/izinler hariç) aynı alanları verir
            var imported = RoundTrip(modules.Single(m => m.Schema == "stok"));
            var expected = ModelReaders.Load(Path.Combine(RepoRoot, "samples", "modular", "stok.yaml"));
            Assert.Equal(["Organizasyon"], imported.DependsOn);
            foreach (var entity in expected.Entities)
            {
                var actual = imported.Entities.Single(e => e.Name == entity.Name);
                Assert.Equal(entity.Kind, actual.Kind);
                Assert.Equal(Shape(entity), Shape(actual, ignore: "Durum"));
                Assert.Equal(entity.Unique, actual.Unique);
                Assert.Equal(entity.Lines?.Name, actual.Lines?.Name);
                if (entity.Lines != null)
                    Assert.Equal(Shape(entity.Lines), Shape(actual.Lines!));
                Assert.Equal(entity.Numbering?.Series, actual.Numbering?.Series);
                Assert.Equal(entity.Numbering?.DateField, actual.Numbering?.DateField);
                Assert.Equal(entity.Projections?.Select(p => (p.Name, string.Join(",", p.By), string.Join(",", p.Sum))),
                    actual.Projections?.Select(p => (p.Name, string.Join(",", p.By), string.Join(",", p.Sum))));
            }
            Assert.Contains(imported.Entities.Single(e => e.Name == "MalzemeFisi").Fields, f => f.Name == "Durum");

            // Eski tarz şema: açıklamalar, noaction/cascade FK, enum, ifadeli/kısmi index, bileşik PK katalogdan okunur
            var satis = modules.Single(m => m.Schema == "satis");
            var musteri = satis.Model.Entities.Single(e => e.Name == "Musteri");
            Assert.Equal("Müşteri kartı", musteri.Description);
            Assert.Equal("Ticari unvan", musteri.Fields.Single(f => f.Name == "Unvan").Description);
            Assert.Equal("KOD", musteri.Fields.Single(f => f.Name == "Kod").Column);
            Assert.Equal(["Kod"], musteri.Unique);
            Assert.Contains("ifadeli tekil index", Notes(satis, "Musteri"));
            var siparis = satis.Model.Entities.Single(e => e.Name == "Siparis");
            Assert.Equal(EntityKinds.Belge, siparis.Kind);
            Assert.Equal(OnDeleteActions.NoAction, siparis.Relations.Single(r => r.FkField == "MusteriId").OnDelete);
            Assert.Equal("Organizasyon.Depo", siparis.Fields.Single(f => f.Name == "DepoId").Ref);
            Assert.Contains("PostgreSQL enum", Notes(satis, "Siparis"));
            Assert.Equal(["ParaBirimi+Tarih"], satis.Model.Entities.Single(e => e.Name == "Kur").Unique);
            Assert.Contains("identity", Notes(satis, "Etiket"));
            RoundTrip(satis);
        }
        finally
        {
            Execute(server!, $"DROP DATABASE IF EXISTS {database} WITH (FORCE)");
        }
    }

    private const string LegacySql = """
        CREATE SCHEMA satis;
        CREATE TYPE satis.siparis_tipi AS ENUM ('normal', 'acil');
        CREATE TABLE satis.musteri (
            id uuid PRIMARY KEY,
            "KOD" varchar(20) NOT NULL,
            unvan varchar(200) NOT NULL,
            vergi_no char(10),
            created_at timestamptz NOT NULL DEFAULT now()
        );
        COMMENT ON TABLE satis.musteri IS 'Müşteri kartı';
        COMMENT ON COLUMN satis.musteri.unvan IS 'Ticari unvan';
        CREATE UNIQUE INDEX ux_musteri_kod ON satis.musteri ("KOD");
        CREATE UNIQUE INDEX ux_musteri_unvan ON satis.musteri (lower(unvan));
        CREATE TABLE satis.siparis (
            id uuid PRIMARY KEY,
            numara varchar(40) NOT NULL UNIQUE,
            tarih date NOT NULL,
            musteri_id uuid NOT NULL REFERENCES satis.musteri(id),
            depo_id uuid NOT NULL REFERENCES organizasyon.depo(id),
            tip satis.siparis_tipi NOT NULL
        );
        CREATE TABLE satis.siparis_kalemi (
            id uuid PRIMARY KEY,
            siparis_id uuid NOT NULL REFERENCES satis.siparis(id) ON DELETE CASCADE,
            sira integer NOT NULL,
            urun_kodu varchar(30) NOT NULL,
            miktar numeric(18,3) NOT NULL
        );
        CREATE TABLE satis.kur (
            para_birimi char(3) NOT NULL,
            tarih date NOT NULL,
            oran numeric(18,6) NOT NULL,
            PRIMARY KEY (para_birimi, tarih)
        );
        CREATE TABLE satis.etiket (
            id integer GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
            ad text NOT NULL,
            sayac integer GENERATED ALWAYS AS IDENTITY,
            ust_id integer REFERENCES satis.etiket(id)
        );
        """;

    private static List<string> Shape(EntityModel entity, string? ignore = null) => entity.Fields
        .Where(f => f.Name != ignore)
        .Select(f => $"{f.Name}:{f.Type}:{f.Nullable}:{f.MaxLength}:{f.Precision}:{f.Scale}:{f.Ref}:{f.Column}")
        .Order(StringComparer.Ordinal)
        .ToList();

    /// <summary>Modülün tasarım zamanı fabrikasıyla (dotnet ef'in kullandığı) PostgreSQL şema script'i.</summary>
    private static string CreateScript(Assembly module)
    {
        var factory = module.GetTypes().Single(t => !t.IsAbstract && t.GetInterfaces()
            .Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IDesignTimeDbContextFactory<>)));
        var instance = Activator.CreateInstance(factory, nonPublic: true)!;
        using var db = (DbContext)factory.GetMethod(nameof(IDesignTimeDbContextFactory<DbContext>.CreateDbContext))!.Invoke(instance, [Array.Empty<string>()])!;
        return db.Database.GenerateCreateScript();
    }

    private static void Execute(string connectionString, string sql)
    {
        using var connection = new NpgsqlConnection(connectionString);
        connection.Open();
        using var command = new NpgsqlCommand(sql, connection);
        command.ExecuteNonQuery();
    }
}
