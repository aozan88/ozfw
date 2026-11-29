using OzFw.ScribanCodeGen.Cli;
using OzFw.ScribanCodeGen.Code;
using OzFw.ScribanCodeGen.Model;
using OzFw.ScribanCodeGen.Readers;
using OzFw.ScribanCodeGen.Sql;

namespace USBS.Tests.CodeGen;

/// <summary>react-prime ön yüz paketi (Aşama 4): modelden TS tipleri, API istemcisi, sayfalar, menü, route'lar.</summary>
public class FrontendGenerationTests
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

    private static IReadOnlyList<GeneratedFile> Frontend(CodeGenModel model) => CSharpLayerGenerator.Generate(PackCatalog.Load("react-prime"), model);

    private static string File(IReadOnlyList<GeneratedFile> files, string suffix) =>
        files.Single(f => f.RelativePath.Replace('\\', '/').EndsWith(suffix, StringComparison.Ordinal)).Content;

    private static CodeGenModel Modular(string yaml) =>
        ModelNormalizer.Normalize(new YamlModelReader().Read(yaml), PackCatalog.Load("modular-rest").ToModelRules());

    [Theory]
    [InlineData("stok.yaml")]
    [InlineData("organizasyon.yaml")]
    public void Repodaki_on_yuz_dosyalari_guncel(string sample)
    {
        var model = ModelReaders.Load(Path.Combine(RepoRoot, "samples", "modular", sample));
        Assert.Equal("react-prime", model.Frontend);
        var files = Frontend(model).Where(f => !f.Scaffold).ToList();

        var stale = files
            .Where(f => !System.IO.File.Exists(Path.Combine(RepoRoot, f.RelativePath)) ||
                        System.IO.File.ReadAllText(Path.Combine(RepoRoot, f.RelativePath)).Replace("\r\n", "\n") != f.Content)
            .Select(f => f.RelativePath)
            .ToList();

        Assert.True(files.Count >= 15, "react-prime beklenenden az dosya üretti");
        Assert.True(stale.Count == 0,
            $"samples/modular/{sample} ile Projects/frontend altındaki üretilmiş dosyalar farklı; generator'ı yeniden çalıştırın:\n" + string.Join("\n", stale));
    }

    [Fact]
    public void Paket_iskelet_calisma_zamani_modul_ve_sayfa_dosyalarini_uretir()
    {
        var files = Frontend(ModelReaders.Load(StokModel));
        var paths = files.Select(f => f.RelativePath.Replace('\\', '/')).ToList();

        // İskelet bir kez (scaffold), çalışma zamanı ve modül dosyaları her üretimde
        Assert.Contains(files, f => f.Scaffold && f.RelativePath.EndsWith("Projects/frontend/USBS/package.json", StringComparison.Ordinal));
        Assert.Contains(files, f => f.Scaffold && f.RelativePath.EndsWith("src/routes/stok/malzeme-fisleri.tsx", StringComparison.Ordinal));
        Assert.Contains(files, f => !f.Scaffold && f.RelativePath.EndsWith("src/ozfw/sayfalar.gen.tsx", StringComparison.Ordinal));
        Assert.Contains("Projects/frontend/USBS/src/moduller/stok/StokBakiyeSayfasi.gen.tsx", paths);
        Assert.Contains("Projects/frontend/USBS/src/routes/stok/stok-bakiyeler.tsx", paths);
        Assert.All(files.Where(f => !f.Scaffold && f.RelativePath.EndsWith(".gen.tsx", StringComparison.Ordinal)),
            f => Assert.StartsWith(CSharpLayerGenerator.GeneratedMarker, f.Content));
        // Çalışma zamanı şablondan geçmez: JSX'teki {{ }} korunur
        Assert.Contains("style={{ width: genislik", File(files, "src/ozfw/sayfalar.gen.tsx"));
    }

    [Fact]
    public void Tipler_govde_ve_lookuplar_backend_dtolariyla_ayni_modelden_gelir()
    {
        var api = File(Frontend(ModelReaders.Load(StokModel)), "src/moduller/stok/api.gen.ts");

        Assert.Contains("export type MalzemeFisiDurumu = \"Taslak\" | \"Onayli\" | \"Iptal\";", api);
        Assert.Contains("  aciklama: string | null;\n  numara: string;\n  durum: MalzemeFisiDurumu;", api);
        Assert.Contains("export interface MalzemeFisiDto extends MalzemeFisiListeDto {\n  satirlar: MalzemeFisiSatiriDto[];", api);
        Assert.Contains("  tersKaydiId: string | null;", api);
        Assert.Contains("export const malzemeFisiler = kaynak<MalzemeFisiListeDto, MalzemeFisiDto, MalzemeFisiKaydet>(\"/api/stok/malzeme-fisleri\");", api);
        Assert.Contains("yukle: () => birimler.secenekler((x) => String(x.ad ?? \"\"), \"ad\"),", api);
        Assert.Contains("yukle: () => malzemeFisiler.secenekler((x) => String(x.numara ?? \"\"), \"numara\"),", api);   // numaralı belge
        Assert.Contains("    kdvOrani: k.kdvOrani as number,\n    aciklama: k.aciklama ?? null,", api);
        Assert.Contains("    aktif: k.aktif ?? false,", api);
        Assert.Contains("export type StokBakiyeFiltresi = {\n  stokKartiId?: string | null;\n  depoId?: string | null;\n};", api);
        Assert.Contains("projeksiyon<StokBakiyeDto, StokBakiyeFiltresi>(\"/api/stok/stok-bakiyeler\")", api);
    }

    [Fact]
    public void Sayfalar_kind_etiket_izin_komut_ve_moduller_arasi_lookup_icerir()
    {
        var files = Frontend(ModelReaders.Load(StokModel));
        var fis = File(files, "stok/MalzemeFisiSayfasi.gen.tsx");

        Assert.Contains("<BelgeSayfasi", fis);
        Assert.Contains("import { depoSecenekleri } from \"@/moduller/organizasyon/api.gen\";", fis);
        Assert.Contains("{ ad: \"depoId\", etiket: \"Depo\", tip: \"referans\", zorunlu: true, siralama: \"depoid\", secenekler: depoSecenekleri }", fis);
        Assert.Contains("{ ad: \"aciklama\", etiket: \"Açıklama\", tip: \"uzunMetin\", azami: 500, siralama: \"aciklama\" }", fis);
        Assert.Contains("{ ad: \"miktar\", etiket: \"Miktar\", tip: \"sayi\", zorunlu: true, ondalik: 4 }", fis);   // satır: sıralama yok
        Assert.Contains("{ ad: \"iptal\", etiket: \"İptal\", durumlar: [\"Taslak\", \"Onayli\"], izin: \"stok.fis.onay\" }", fis);
        Assert.Contains("durumEtiketleri={{ Onayli: \"Onaylı\", Iptal: \"İptal\" }}", fis);
        Assert.Contains("okumaIzni={\"stok.fis.okuma\"}", fis);

        Assert.Contains("<DefterSayfasi", File(files, "stok/StokHareketSayfasi.gen.tsx"));
        var kart = File(files, "stok/StokKartiSayfasi.gen.tsx");
        Assert.Contains("<TanimSayfasi", kart);
        Assert.Contains("etiket: \"KDV oranı\"", kart);
        Assert.Contains("kolonlar={[\"kod\", \"ad\", \"birimId\", \"kdvOrani\"]}", kart);

        var menu = File(files, "stok/menu.gen.ts");
        Assert.Contains("{ baslik: \"Stok bakiyeleri\", yol: \"/stok/stok-bakiyeler\", izin: \"stok.fis.okuma\" }", menu);
        Assert.Contains("createFileRoute(\"/stok/malzeme-fisleri\")", File(files, "routes/stok/malzeme-fisleri.tsx"));
    }

    [Fact]
    public void Etiketler_varsayilan_olarak_addan_turetilir_bilinmeyen_etiket_anahtari_hata_verir()
    {
        var model = Modular("""
            module: Satis
            pack: modular-rest
            aggregates:
              - name: CariHesap
                fields: { kod: string(20)!, vergiDairesiAdi: string(100), ustHesapId: ref(CariHesap) }
            """);
        var sayfa = File(Frontend(model), "satis/CariHesapSayfasi.gen.tsx");
        Assert.Contains("baslik={\"Cari hesap\"}", sayfa);
        Assert.Contains("etiket: \"Vergi dairesi adi\"", sayfa);
        Assert.Contains("{ ad: \"ustHesapId\", etiket: \"Ust hesap\", tip: \"referans\", siralama: \"usthesapid\", secenekler: cariHesapSecenekleri }", sayfa);
        Assert.Contains("type CariHesapDto, type CariHesapFiltresi, cariHesapSecenekleri } from \"./api.gen\";", sayfa);   // kendine referans

        var ex = Assert.Throws<ModelValidationException>(() => Modular("""
            module: Satis
            pack: modular-rest
            aggregates:
              - name: Cari
                fields: { kod: string(20)! }
                ui: { labels: { yok: Etiket } }
            """));
        Assert.Contains("ui.labels: alan bulunamadı 'Yok'", ex.Message);
    }

    [Fact]
    public void Cli_on_yuz_paketini_backend_paketiyle_dogrular()
    {
        var root = Path.Combine(Path.GetTempPath(), "ozfw-frontend-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var classic = Path.Combine(root, "ornek.yaml");
            System.IO.File.WriteAllText(classic, "module: Ornek\nfrontend: react-prime\naggregates:\n  - name: Urun\n    fields: { kod: string(20)! }\n");
            var error = new StringWriter();
            Assert.Equal(CodeGenCli.ModelError, CodeGenCli.Run(["--model", classic, "--root", root, "--dry-run"], new StringWriter(), error));
            Assert.Contains("'react-prime' ön yüz paketi 'classic-usbs' backend'iyle çalışmaz", error.ToString());

            var plain = Path.Combine(root, "depo.yaml");
            System.IO.File.WriteAllText(plain, "module: Depo\npack: modular-rest\naggregates:\n  - name: Raf\n    fields: { kod: string(20)! }\n");
            error = new StringWriter();
            Assert.Equal(CodeGenCli.UsageError, CodeGenCli.Run(["--model", plain, "--root", root, "--only", "frontend"], new StringWriter(), error));
            Assert.Contains("Ön yüz paketi yok", error.ToString());

            // --frontend modeldekini sağlar; --only frontend backend dosyalarını yetim saymaz
            var output = new StringWriter();
            Assert.Equal(CodeGenCli.Ok, CodeGenCli.Run(["--model", plain, "--root", root, "--no-sln"], output, new StringWriter()));
            Assert.DoesNotContain("frontend", output.ToString());
            output = new StringWriter();
            Assert.Equal(CodeGenCli.Ok, CodeGenCli.Run(["--model", plain, "--root", root, "--frontend", "react-prime", "--only", "frontend"], output, new StringWriter()));
            Assert.Contains("paket modular-rest + react-prime", output.ToString());
            Assert.Contains("[yeni] Projects/frontend/USBS/src/moduller/depo/RafSayfasi.gen.tsx", output.ToString());
            Assert.DoesNotContain("artık üretilmiyor", output.ToString());
            Assert.Equal(CodeGenCli.Ok, CodeGenCli.Run(["--model", plain, "--root", root, "--frontend", "react-prime", "--check"], new StringWriter(), new StringWriter()));

            error = new StringWriter();
            Assert.Equal(CodeGenCli.ModelError, CodeGenCli.Run(["--model", plain, "--root", root, "--pack", "react-prime", "--dry-run"], new StringWriter(), error));
            Assert.Contains("bir ön yüz paketi; 'pack' backend paketi olmalı", error.ToString());
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
