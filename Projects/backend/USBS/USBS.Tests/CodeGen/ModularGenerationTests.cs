using OzFw.ScribanCodeGen.Cli;
using OzFw.ScribanCodeGen.Code;
using OzFw.ScribanCodeGen.Model;
using OzFw.ScribanCodeGen.Readers;

namespace USBS.Tests.CodeGen;

/// <summary>Pack sistemi, YAML model, belge/defter/ref kuralları, manifest ve --check (Aşama 2).</summary>
public class ModularGenerationTests
{
    private static readonly string RepoRoot = FindRepoRoot();
    private static readonly string StokModel = Path.Combine(RepoRoot, "samples", "modular", "stok.yaml");

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "samples", "modular")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("Repo kökü bulunamadı");
    }

    private static CodeGenModel Modular(string yaml) =>
        ModelNormalizer.Normalize(new YamlModelReader().Read(yaml), PackCatalog.Load("modular-rest").ToModelRules());

    [Theory]
    [InlineData("stok.yaml")]
    [InlineData("organizasyon.yaml")]
    public void Repodaki_modular_ornek_dosyalari_guncel(string sample)
    {
        var model = ModelReaders.Load(Path.Combine(RepoRoot, "samples", "modular", sample));
        var files = CSharpLayerGenerator.Generate(PackCatalog.Load(model.Pack), model).Where(f => !f.Scaffold).ToList();

        var stale = files
            .Where(f => !File.Exists(Path.Combine(RepoRoot, f.RelativePath)) ||
                        File.ReadAllText(Path.Combine(RepoRoot, f.RelativePath)).Replace("\r\n", "\n") != f.Content)
            .Select(f => f.RelativePath)
            .ToList();

        Assert.True(files.Count > 10, "modular-rest beklenenden az dosya üretti");
        Assert.True(stale.Count == 0,
            $"samples/modular/{sample} ile repo'daki üretilmiş dosyalar farklı; generator'ı yeniden çalıştırın:\n" + string.Join("\n", stale));
    }

    [Fact]
    public void Numara_projeksiyon_tuketici_ve_sorgu_normalize_edilir()
    {
        var model = ModelReaders.Load(StokModel);

        var fis = model.Entities.Single(e => e.Name == "MalzemeFisi");
        Assert.Equal("MF", fis.Numbering!.Series);
        Assert.Equal("Tarih", fis.Numbering.DateField);
        Assert.True(fis.Numbering.Yearly);
        Assert.Equal(6, fis.Numbering.Digits);

        var bakiye = Assert.Single(model.Entities.Single(e => e.Name == "StokHareket").Projections!);
        Assert.Equal(["StokKartiId", "DepoId"], bakiye.By);
        Assert.Equal(["Miktar"], bakiye.Sum);
        Assert.Equal("StokBakiyeler", bakiye.DbSetName);
        Assert.Equal("stok_bakiye", bakiye.Table);

        Assert.Equal(["MalzemeFisiOnaylandi", "MalzemeFisiIptalEdildi"], model.Consumes!.Select(c => c.Event));
        var sorgu = Assert.Single(model.Queries!);
        Assert.Equal("StokBakiyesi", sorgu.Name);
        Assert.Equal(["StokKartiId", "DepoId"], sorgu.Parameters.Select(p => p.Name));
        Assert.Equal("decimal", sorgu.Returns);
    }

    [Fact]
    public void Baska_modulun_olayini_tuketen_isleyici_ve_contracts_referansi_uretilir()
    {
        var model = Modular("""
            module: Fatura
            namespace: Erp
            dependsOn: [Irsaliye]
            events:
              consumes:
                - Irsaliye.IrsaliyeOnaylandi: { handler: IrsaliyedenFatura }
            queries:
              - name: acikTutar
                parameters: { cariId: Guid, tarih: "DateOnly?" }
                returns: decimal
            aggregates:
              - name: Fatura
                fields: { no: string(20)! }
            """);
        var files = CSharpLayerGenerator.Generate(PackCatalog.Load("modular-rest"), model).ToDictionary(f => f.RelativePath, f => f.Content);
        string File(string suffix) => files.Single(kv => kv.Key.EndsWith(suffix, StringComparison.Ordinal)).Value;

        var handler = File("Handlers/IrsaliyedenFatura.g.cs");
        Assert.Contains("using Erp.Modules.Irsaliye.Contracts;", handler);
        Assert.Contains("IIntegrationEventHandler<IrsaliyeOnaylandi>", handler);
        Assert.Contains("TryBeginInboxAsync(olay, nameof(IrsaliyedenFatura)", handler);
        Assert.Contains("AddIntegrationEventHandler<Erp.Modules.Irsaliye.Contracts.IrsaliyeOnaylandi, IrsaliyedenFatura>()", File("FaturaModule.g.cs"));
        Assert.Contains(@"..\..\Irsaliye\Erp.Modules.Irsaliye.Contracts\Erp.Modules.Irsaliye.Contracts.csproj", File("Dependencies.g.props"));
        Assert.Contains("Task<decimal> AcikTutarAsync(Guid cariId, DateOnly? tarih, CancellationToken ct);", File("IFaturaSorgulari.g.cs"));
        Assert.Contains("module == \"Fatura\" && entity is \"Fatura\"", File("FaturaReferenceValidator.g.cs"));
    }

    [Fact]
    public void Numara_projeksiyon_tuketici_ve_sorgu_dogrulamalari()
    {
        var ex = Assert.Throws<ModelValidationException>(() => Modular("""
            module: Satis
            events:
              consumes:
                - SiparisKapandi: { handler: Kapanis }
                - Cari.CariAcildi: { handler: CariIsleyici }
            queries:
              - name: tutar
                returns: para
            aggregates:
              - name: Musteri
                numbering: { series: MS }
                fields: { ad: string!, numara: string }
              - name: Hareket
                kind: defter
                fields:
                  tutar: decimal(18,2)!
                  aciklama: string
                  tersKaydiId: Guid
                projections:
                  - Ozet: { by: [aciklama], sum: [aciklama] }
            """));

        Assert.Contains(ex.Errors, e => e.Contains("numbering yalnızca kind: belge"));
        Assert.Contains(ex.Errors, e => e.Contains("'Numara' alanı tanımlanamaz"));
        Assert.Contains(ex.Errors, e => e.Contains("'TersKaydiId' defterde ayrılmıştır"));
        Assert.Contains(ex.Errors, e => e.Contains("sum alanı 'Aciklama'") && e.Contains("decimal"));
        Assert.Contains(ex.Errors, e => e.Contains("'Aciklama' hem by hem sum"));
        Assert.Contains(ex.Errors, e => e.Contains("'SiparisKapandi'") && e.Contains("hiçbir komut bu olayı yayınlamıyor"));
        Assert.Contains(ex.Errors, e => e.Contains("'Cari.CariAcildi'") && e.Contains("dependsOn"));
        Assert.Contains(ex.Errors, e => e.Contains("Sorgu 'Tutar' dönüş tipi geçersiz"));
    }

    [Fact]
    public void Tirnaksiz_sorgu_imzasi_anlasilir_hata_verir()
    {
        var ex = Assert.Throws<ModelReadException>(() => new YamlModelReader().Read("""
            module: Stok
            queries:
              - bakiye(kartId: Guid) -> decimal
            """));

        Assert.Contains("tırnak", ex.Message);
    }

    [Fact]
    public void Yaml_modeli_normalize_edilir()
    {
        var model = ModelReaders.Load(StokModel);

        Assert.Equal("modular-rest", model.Pack);
        Assert.Equal(["Organizasyon"], model.DependsOn);
        Assert.Equal("fis.onay", model.Permissions!.Last().Code);

        var birim = model.Entities.Single(e => e.Name == "Birim");
        Assert.Equal(EntityKinds.Tanim, birim.Kind);
        Assert.Equal("Birimler", birim.DbSetName);
        Assert.Equal(["Kod"], birim.Unique);
        Assert.False(birim.Fields.Single(f => f.Name == "Kod").Nullable);
        Assert.Equal(20, birim.Fields.Single(f => f.Name == "Kod").MaxLength);

        var fis = model.Entities.Single(e => e.Name == "MalzemeFisi");
        Assert.Equal(EntityKinds.Belge, fis.Kind);
        Assert.Equal(["Taslak", "Onayli", "Iptal"], fis.States);
        Assert.Equal(["Taslak", "Onayli"], fis.Commands!.Single(c => c.Name == "Iptal").From);
        Assert.Equal("fis.onay", fis.Commands![0].Permission);

        // Modüller arası ref FK/ilişki üretmez (E7); yerel ref ilişkiye dönüşür
        var depo = fis.Fields.Single(f => f.Name == "DepoId");
        Assert.Equal("Organizasyon.Depo", depo.Ref);
        Assert.Equal("Guid", depo.Type);
        Assert.Empty(fis.Relations);
        Assert.Equal(["StokKarti", "Birim"], fis.Lines!.Relations.Select(r => r.Target));
        Assert.True(fis.Lines.Relations.All(r => r.Required == true));
    }

    [Fact]
    public void Classic_paket_belgeyi_ve_moduller_arasi_refi_reddeder()
    {
        var ex = Assert.Throws<ModelValidationException>(() => ModelNormalizer.Normalize(new YamlModelReader().Read("""
            module: Eski
            dependsOn: [Organizasyon]
            aggregates:
              - name: Fis
                kind: belge
                fields:
                  depoId: ref(Organizasyon.Depo)!
            """)));

        Assert.Contains(ex.Errors, e => e.Contains("'belge'") && e.Contains("classic-usbs"));
        Assert.Contains(ex.Errors, e => e.Contains("modüller arası referansı desteklemiyor"));
    }

    [Fact]
    public void Modular_dogrulama_hatalari_tek_seferde_toplanir()
    {
        var ex = Assert.Throws<ModelValidationException>(() => Modular("""
            module: Satis
            permissions: [siparis.yazma]
            aggregates:
              - name: Siparis
                kind: belge
                fields:
                  durum: int!
                  depoId: ref(Organizasyon.Depo)!
                  satirRef: ref(SiparisSatiri)
                lines:
                  name: SiparisSatiri
                  fields: { siparisId: Guid! }
                states: [Taslak, Onayli]
                commands:
                  - onayla: { from: Bekliyor, to: Onayli, permission: siparis.onay, raises: SiparisOnaylandi }
                  - kapat: { from: Onayli, to: Onayli, raises: SiparisOnaylandi }
              - name: Musteri
                fields: { ad: string! }
                states: [Aktif]
            """));

        Assert.Contains(ex.Errors, e => e.Contains("'Organizasyon' dependsOn listesinde olmalı"));
        Assert.Contains(ex.Errors, e => e.Contains("'Bekliyor' durumu states içinde yok"));
        Assert.Contains(ex.Errors, e => e.Contains("'siparis.onay' modülün permissions listesinde tanımlı değil"));
        Assert.Contains(ex.Errors, e => e.Contains("satır varlığına ('SiparisSatiri') referans verilemez"));
        Assert.Contains(ex.Errors, e => e.Contains("'Durum' alanı tanımlanamaz"));
        Assert.Contains(ex.Errors, e => e.Contains("SiparisSatiri.SiparisId") && e.Contains("otomatik eklenen"));
        Assert.Contains(ex.Errors, e => e.Contains("'SiparisOnaylandi'") && e.Contains("birden fazla komutta"));
        Assert.Contains(ex.Errors, e => e.Contains("'Musteri'") && e.Contains("yalnızca kind: belge"));
    }

    [Fact]
    public void Yaml_bilinmeyen_anahtar_satir_numarasiyla_reddedilir()
    {
        var ex = Assert.Throws<ModelReadException>(() => new YamlModelReader().Read("""
            module: Stok
            aggregates:
              - name: Birim
                fieldz: { kod: string! }
            """));

        Assert.Contains("Satır 4", ex.Message);
        Assert.Contains("'fieldz'", ex.Message);
    }

    [Fact]
    public void Akis_yazimindaki_virgullu_tip_anlasilir_hata_verir()
    {
        var ex = Assert.Throws<ModelReadException>(() => new YamlModelReader().Read("""
            module: Stok
            aggregates:
              - name: Hareket
                fields: { miktar: decimal(18,4)! }
            """));

        Assert.Contains("tırnaklayın", ex.Message);
    }

    [Fact]
    public void Manifest_elle_degistirilen_dosyayi_korur_ve_check_sapmayi_bildirir()
    {
        var root = Path.Combine(Path.GetTempPath(), "ozfw-manifest-" + Guid.NewGuid().ToString("N"));
        try
        {
            int Run(params string[] extra) =>
                CodeGenCli.Run(["--model", StokModel, "--root", root, "--no-sln", .. extra], new StringWriter(), new StringWriter());

            Assert.Equal(CodeGenCli.Drift, Run("--check"));
            Assert.Equal(CodeGenCli.Ok, Run());
            Assert.True(File.Exists(Path.Combine(root, GenerationManifest.RelativePath)));
            Assert.Equal(CodeGenCli.Ok, Run("--check"));

            // auto-generated başlığı korunsa bile elle yapılan değişiklik manifest özetinden yakalanır
            var file = Directory.GetFiles(root, "BirimServisi.g.cs", SearchOption.AllDirectories).Single();
            var edited = File.ReadAllText(file) + "// elle eklendi\n";
            File.WriteAllText(file, edited);

            var output = new StringWriter();
            Assert.Equal(CodeGenCli.Ok, CodeGenCli.Run(["--model", StokModel, "--root", root, "--no-sln"], output, new StringWriter()));
            Assert.Contains("atlandı: son üretimden sonra elle değiştirilmiş", output.ToString());
            Assert.Equal(edited, File.ReadAllText(file));
            Assert.Equal(CodeGenCli.Drift, Run("--check"));

            Assert.Equal(CodeGenCli.Ok, Run("--force"));
            Assert.DoesNotContain("elle eklendi", File.ReadAllText(file));
            Assert.Equal(CodeGenCli.Ok, Run("--check"));

            // Scaffold dosyaları geliştiriciye aittir: değiştirilmeleri sapma sayılmaz
            var stub = Directory.GetFiles(root, "BirimServisi.cs", SearchOption.AllDirectories).Single();
            File.AppendAllText(stub, "// kendi kodum\n");
            Assert.Equal(CodeGenCli.Ok, Run("--check"));

            // Paket SQL hedefini desteklemiyor; bilinmeyen paket model hatasıdır
            Assert.Equal(CodeGenCli.UsageError, Run("--only", "sql"));
            Assert.Equal(CodeGenCli.ModelError, Run("--pack", "yok-boyle-paket"));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Turkce_cogul_ve_kebab_adlari()
    {
        Assert.Equal("Birimler", Naming.TurkishPlural("Birim"));
        Assert.Equal("Markalar", Naming.TurkishPlural("Marka"));
        Assert.Equal("StokHareketler", Naming.TurkishPlural("StokHareket"));
        Assert.Equal("malzeme-fisi", Naming.ToKebab("MalzemeFisi"));
        Assert.Equal("@event", Naming.ToCamelIdentifier("Event"));
    }
}
