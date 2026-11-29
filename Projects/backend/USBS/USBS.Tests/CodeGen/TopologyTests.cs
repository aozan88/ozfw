using OzFw.ScribanCodeGen.Cli;
using OzFw.ScribanCodeGen.Code;
using OzFw.ScribanCodeGen.Model;
using OzFw.ScribanCodeGen.Readers;

namespace USBS.Tests.CodeGen;

/// <summary>ozfw.topology.yaml ve host üretimi (Aşama 5a).</summary>
public class TopologyTests
{
    private static readonly string RepoRoot = FindRepoRoot();
    private static readonly string SampleTopology = Path.Combine(RepoRoot, "samples", "modular", "ozfw.topology.yaml");

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "samples", "modular")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("Repo kökü bulunamadı");
    }

    private static CodeGenModel Modul(string module, params string[] dependsOn) =>
        ModelNormalizer.Normalize(new YamlModelReader().Read($"""
            module: {module}
            pack: modular-rest
            namespace: USBS
            {(dependsOn.Length > 0 ? $"dependsOn: [{string.Join(", ", dependsOn)}]" : "")}
            aggregates:
              - name: {module}Kaydi
                fields: {"{"} kod: string(20)! {"}"}
            """), PackCatalog.Load("modular-rest").ToModelRules());

    private static List<string> Hatalar(string topologyYaml, params CodeGenModel[] models)
    {
        var errors = new List<string>();
        TopologyLoader.Validate(TopologyLoader.Read(topologyYaml), models, errors);
        return errors;
    }

    [Fact]
    public void Repodaki_ornek_topoloji_ve_host_dosyalari_guncel()
    {
        var loaded = TopologyLoader.Load(SampleTopology);
        Assert.Equal(["Organizasyon", "Stok"], loaded.Models.Select(m => m.Model.Module));
        var files = CSharpLayerGenerator.GenerateHosts(PackCatalog.Load("modular-host"), TopologyView.From(loaded)).Where(f => !f.Scaffold).ToList();

        var stale = files.Where(f => !File.Exists(Path.Combine(RepoRoot, f.RelativePath)) ||
                                     File.ReadAllText(Path.Combine(RepoRoot, f.RelativePath)).Replace("\r\n", "\n") != f.Content)
            .Select(f => f.RelativePath).ToList();
        Assert.Equal(2, files.Count);
        Assert.True(stale.Count == 0, "Host dosyaları topolojiyle uyuşmuyor; --topology ile yeniden üretin:\n" + string.Join("\n", stale));
    }

    [Fact]
    public void Host_projesi_modul_listesi_referanslar_ve_gelistirme_ayarlariyla_uretilir()
    {
        var files = CSharpLayerGenerator.GenerateHosts(PackCatalog.Load("modular-host"), TopologyView.From(TopologyLoader.Load(SampleTopology)));
        string Dosya(string ad) => files.Single(f => f.RelativePath.EndsWith("/" + ad, StringComparison.Ordinal)).Content;
        const string dir = "Projects/backend/USBS/Hosts/USBS.Hosts.Api/";

        Assert.All(files, f => Assert.StartsWith(dir, f.RelativePath));
        Assert.Contains("new USBS.Modules.Organizasyon.OrganizasyonModule(),\n            new USBS.Modules.Stok.StokModule(),", Dosya("Modules.g.cs"));
        Assert.Contains(@"<ProjectReference Include=""..\..\Modules\Stok\USBS.Modules.Stok\USBS.Modules.Stok.csproj"" />", Dosya("Modules.g.props"));
        Assert.Contains(@"..\..\..\..\..\Frameworks\OzFw\OzFw.Modular\OzFw.Modular\OzFw.Modular.csproj", Dosya("USBS.Hosts.Api.csproj"));
        var program = Dosya("Program.cs");
        Assert.Contains("builder.Services.AddOzFwDevelopmentIdentity();", program);
        Assert.Contains("app.MapOzFwDevelopmentToken();", program);
        Assert.Contains("await app.InitializeOzFwModulesAsync();", program);
        Assert.Contains("\"applicationUrl\": \"http://localhost:5000\"", Dosya("launchSettings.json"));
        Assert.Contains("\"CreateTablesWithoutMigrations\": true", Dosya("appsettings.Development.json"));
        Assert.Contains("Database=usbs;", Dosya("appsettings.Development.json"));
        Assert.Contains("\"SecretKey\": \"\"", Dosya("appsettings.json"));   // üretimde anahtar verilmezse açılışta hata
        Assert.True(files.Single(f => f.RelativePath.EndsWith("Program.cs", StringComparison.Ordinal)).Scaffold);
    }

    [Fact]
    public void Dogrulama_farkli_hostlar_arasi_bagimliligi_ve_tutarsizliklari_reddeder()
    {
        var org = Modul("Organizasyon");
        var stok = Modul("Stok", "Organizasyon");

        Assert.Empty(Hatalar("models: [a]\nhosts:\n  - { name: Api, modules: [Organizasyon, Stok] }", org, stok));

        var ayri = Hatalar("models: [a]\nhosts:\n  - { name: Org, modules: [Organizasyon] }\n  - { name: Stok, modules: [Stok] }", org, stok);
        Assert.Contains(ayri, e => e.Contains("'Stok' (Stok) 'Organizasyon' (Org) modülüne bağımlı") && e.Contains("Aşama 5b"));

        var hatalar = Hatalar("models: [a]\nhosts:\n  - { name: Api, port: 5000, modules: [Organizasyon, Cari] }\n  - { name: Iki, port: 5000, modules: [Organizasyon] }", org, stok);
        Assert.Contains(hatalar, e => e.Contains("'Cari' modülünün modeli yok"));
        Assert.Contains(hatalar, e => e.Contains("'Organizasyon' modülü birden fazla host'ta"));
        Assert.Contains(hatalar, e => e.Contains("Aynı portu kullanan host'lar"));
        Assert.Contains(hatalar, e => e.Contains("'Stok' modülü hiçbir host'ta değil"));

        var classic = ModelNormalizer.Normalize(new YamlModelReader().Read("module: Eski\naggregates:\n  - name: Kayit\n    fields: { kod: string(20)! }\n"));
        Assert.Contains(Hatalar("models: [a]\nhosts:\n  - { name: Api, modules: [Eski] }", classic), e => e.Contains("yalnızca modular-rest"));

        var ex = Assert.Throws<ModelReadException>(() => TopologyLoader.Read("models: [a]\nhosts:\n  - { name: Api, modules: [X], replicas: 2 }"));
        Assert.Contains("bilinmeyen anahtar 'replicas'", ex.Message);
    }

    [Fact]
    public void Topoloji_komutu_tum_modulleri_ve_hostlari_tek_seferde_uretir()
    {
        var root = Path.Combine(Path.GetTempPath(), "ozfw-topoloji-" + Guid.NewGuid().ToString("N"));
        var samples = Path.Combine(root, "model");
        Directory.CreateDirectory(samples);
        try
        {
            foreach (var file in new[] { "organizasyon.yaml", "stok.yaml", "ozfw.topology.yaml" })
                File.Copy(Path.Combine(RepoRoot, "samples", "modular", file), Path.Combine(samples, file));
            var topology = Path.Combine(samples, "ozfw.topology.yaml");

            var output = new StringWriter();
            Assert.Equal(CodeGenCli.Ok, CodeGenCli.Run(["--topology", topology, "--root", root, "--no-sln"], output, new StringWriter()));
            var text = output.ToString();
            Assert.Contains("Topoloji: 2 modül, 1 host (Api: Organizasyon, Stok)", text);
            Assert.Contains("[yeni] Projects/backend/USBS/Modules/Stok/USBS.Modules.Stok/StokModule.g.cs", text);
            Assert.Contains("[yeni] Projects/frontend/USBS/src/moduller/stok/api.gen.ts", text);
            Assert.Contains("[yeni] Projects/backend/USBS/Hosts/USBS.Hosts.Api/Modules.g.cs", text);
            Assert.Contains("Projects/backend/USBS/Hosts/USBS.Hosts.Api/Program.cs", text);

            Assert.Equal(CodeGenCli.Ok, CodeGenCli.Run(["--topology", topology, "--root", root, "--check"], new StringWriter(), new StringWriter()));

            // Topoloji değişince (modül listesi) host dosyası sapar; --check yakalar
            File.WriteAllText(Path.Combine(root, "Projects/backend/USBS/Hosts/USBS.Hosts.Api/Modules.g.props"), "<Project />");
            Assert.Equal(CodeGenCli.Drift, CodeGenCli.Run(["--topology", topology, "--root", root, "--check"], new StringWriter(), new StringWriter()));

            var error = new StringWriter();
            Assert.Equal(CodeGenCli.UsageError, CodeGenCli.Run(["--topology", topology, "--model", "x.yaml"], new StringWriter(), error));
            Assert.Contains("birlikte verilemez", error.ToString());
            error = new StringWriter();
            Assert.Equal(CodeGenCli.UsageError, CodeGenCli.Run(["--topology", topology, "--pack", "modular-rest"], new StringWriter(), error));
            Assert.Contains("--pack tek model içindir", error.ToString());
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
