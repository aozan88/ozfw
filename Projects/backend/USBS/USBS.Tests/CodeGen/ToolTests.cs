using OzFw.ScribanCodeGen.Cli;
using OzFw.ScribanCodeGen.Code;
using OzFw.ScribanCodeGen.Readers;
using OzFw.ScribanCodeGen.Sql;

namespace USBS.Tests.CodeGen;

/// <summary>ozfw aracı (Aşama 6): komutlar, init, OzFW kütüphanelerine proje/paket referansı.</summary>
public class ToolTests
{
    private static readonly string RepoRoot = FindRepoRoot();

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "samples", "modular")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("Repo kökü bulunamadı");
    }

    private static (int Code, string Output, string Error) Ozfw(params string[] args)
    {
        var (output, error) = (new StringWriter(), new StringWriter());
        var code = CodeGenCli.Run(args, output, error);
        return (code, output.ToString(), error.ToString());
    }

    private static string TempDir(string name)
    {
        var dir = Path.Combine(Path.GetTempPath(), $"ozfw-{name}-" + Guid.NewGuid().ToString("N")[..8], "Siparis");
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Fact]
    public void Komutlar_surum_yardim_ve_bilinmeyen_komut()
    {
        Assert.Equal((CodeGenCli.Ok, $"ozfw {ToolInfo.Version}\n"), (Ozfw("--version").Code, Ozfw("--version").Output.Replace("\r\n", "\n")));
        Assert.Equal("1.0.1", ToolInfo.Version);

        var help = Ozfw("help");
        Assert.Equal(CodeGenCli.Ok, help.Code);
        Assert.Contains("ozfw init", help.Output);
        Assert.Contains("ozfw gen", help.Output);

        Assert.Equal(CodeGenCli.UsageError, Ozfw().Code);   // argümansız: yardım, dosya yazmaz
        var unknown = Ozfw("uret");
        Assert.Equal(CodeGenCli.UsageError, unknown.Code);
        Assert.Contains("Bilinmeyen komut: 'uret'", unknown.Error);
    }

    [Fact]
    public void Parola_ozeti_aspnet_core_identity_ile_dogrulanir()
    {
        var (code, output, _) = Ozfw("parola-ozeti", "Gizli.123");
        Assert.Equal(CodeGenCli.Ok, code);
        var hasher = new Microsoft.AspNetCore.Identity.PasswordHasher<object>();
        Assert.Equal(Microsoft.AspNetCore.Identity.PasswordVerificationResult.Success, hasher.VerifyHashedPassword(new object(), output.Trim(), "Gizli.123"));
        Assert.Equal(Microsoft.AspNetCore.Identity.PasswordVerificationResult.Failed, hasher.VerifyHashedPassword(new object(), output.Trim(), "yanlis"));
        Assert.Equal(CodeGenCli.UsageError, Ozfw("parola-ozeti").Code);
    }

    [Fact]
    public void Arac_derlendigi_cozumun_paket_surumlerini_tasir()
    {
        foreach (var package in InitCli.RequiredPackages)
            Assert.True(ToolInfo.PackageVersions.ContainsKey(package), $"'{package}' sürümü araçta yok (Directory.Packages.props)");
        Assert.Equal(ToolInfo.Version, ToolInfo.PackageVersions["OzFw.Modular"]);

        var props = File.ReadAllText(Path.Combine(RepoRoot, "Directory.Packages.props"));
        Assert.Contains($"<PackageVersion Include=\"xunit.v3\" Version=\"{ToolInfo.PackageVersions["xunit.v3"]}\" />", props);
    }

    [Fact]
    public void Repo_icinde_proje_disinda_paket_referansi_uretilir()
    {
        Assert.Equal(FrameworkReference.Project, ToolInfo.Detect(RepoRoot));
        Assert.Equal(FrameworkReference.Package, ToolInfo.Detect(Path.GetTempPath()));

        var model = ModelReaders.Load(Path.Combine(RepoRoot, "samples", "modular", "organizasyon.yaml"));
        var pack = PackCatalog.Load("modular-rest");
        string Csproj(IReadOnlyList<GeneratedFile> files, string suffix) => files.Single(f => f.RelativePath.EndsWith(suffix, StringComparison.Ordinal)).Content;

        // Proje modu, repodaki (bir kez üretilmiş) proje dosyalarıyla birebir aynı: davranış değişmedi
        var project = CSharpLayerGenerator.Generate(pack, model);
        foreach (var suffix in new[] { "USBS.Modules.Organizasyon.csproj", "USBS.Modules.Organizasyon.Contracts.csproj", "USBS.Modules.Organizasyon.Tests.csproj" })
        {
            var file = project.Single(f => f.RelativePath.EndsWith(suffix, StringComparison.Ordinal));
            Assert.Equal(File.ReadAllText(Path.Combine(RepoRoot, file.RelativePath)).Replace("\r\n", "\n"), file.Content);
        }

        var package = CSharpLayerGenerator.Generate(pack, model, framework: FrameworkReference.Package);
        Assert.Contains("<PackageReference Include=\"OzFw.Modular\" />", Csproj(package, "USBS.Modules.Organizasyon.csproj"));
        Assert.Contains("<PackageReference Include=\"OzFw.Modular.Abstractions\" />", Csproj(package, "Contracts.csproj"));
        Assert.Contains("<PackageReference Include=\"OzFw.Modular.Testing\" />", Csproj(package, "Tests.csproj"));
        Assert.DoesNotContain(package, f => f.Content.Contains(@"Frameworks\OzFw", StringComparison.Ordinal));
    }

    [Fact]
    public void Init_cozum_iskeleti_kurar_gen_paket_moduyla_uretir_ve_check_temiz()
    {
        var dir = TempDir("init");
        try
        {
            var init = Ozfw("init", "--dir", dir);
            Assert.Equal(CodeGenCli.Ok, init.Code);
            Assert.Contains("Siparis (Katalog modülüyle)", init.Output);
            foreach (var file in new[] { "ozfw.topology.yaml", "model/katalog.yaml", "global.json", "Directory.Build.props", "Directory.Packages.props", "Projects/backend/Siparis/Siparis.sln", ".gitignore" })
                Assert.True(File.Exists(Path.Combine(dir, file)), file);
            Assert.False(File.Exists(Path.Combine(dir, "nuget.config")));
            var props = File.ReadAllText(Path.Combine(dir, "Directory.Packages.props"));
            Assert.Contains($"<PackageVersion Include=\"OzFw.Modular\" Version=\"{ToolInfo.Version}\" />", props);
            Assert.DoesNotContain("Version=\"?\"", props);
            Assert.Contains("\"runner\": \"Microsoft.Testing.Platform\"", File.ReadAllText(Path.Combine(dir, "global.json")));

            // İkinci init var olana dokunmaz
            File.WriteAllText(Path.Combine(dir, "model", "katalog.yaml"), File.ReadAllText(Path.Combine(dir, "model", "katalog.yaml")) + "# elle\n");
            Assert.Contains("[korundu] model/katalog.yaml", Ozfw("init", "--dir", dir).Output);
            Assert.EndsWith("# elle\n", File.ReadAllText(Path.Combine(dir, "model", "katalog.yaml")));

            // gen: topolojiyi kökte bulur; repo dışında olduğu için paket referansı; tüm paketler props'ta (not yok)
            var gen = Ozfw("gen", "--root", dir);
            Assert.Equal(CodeGenCli.Ok, gen.Code);
            Assert.Contains("Topoloji: 1 modül, 1 host (Api: Katalog)", gen.Output);
            Assert.Contains("[sln] 3 proje Siparis.sln içine eklendi (Modules/Katalog).", gen.Output);
            Assert.Contains("[sln] 1 proje Siparis.sln içine eklendi (Hosts).", gen.Output);
            Assert.DoesNotContain("Directory.Packages.props'a ekleyin", gen.Output);
            Assert.Contains("<PackageReference Include=\"OzFw.Modular\" />",
                File.ReadAllText(Path.Combine(dir, "Projects/backend/Siparis/Hosts/Siparis.Hosts.Api/Siparis.Hosts.Api.csproj")));
            Assert.Contains("\"/api/katalog/urunler\"", File.ReadAllText(Path.Combine(dir, "Projects/frontend/Siparis/src/moduller/katalog/api.gen.ts")));
            Assert.Contains("Siparis.Modules.Katalog.csproj", File.ReadAllText(Path.Combine(dir, "Projects/backend/Siparis/Siparis.sln")));

            Assert.Equal(CodeGenCli.Ok, Ozfw("check", "--root", dir).Code);
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(dir)!, recursive: true);
        }
    }

    [Fact]
    public void Paket_modunda_eksik_paket_surumleri_bildirilir()
    {
        var dir = TempDir("eksik");
        try
        {
            File.Copy(Path.Combine(RepoRoot, "samples", "modular", "organizasyon.yaml"), Path.Combine(dir, "organizasyon.yaml"));
            File.WriteAllText(Path.Combine(dir, "Directory.Packages.props"),
                "<Project><ItemGroup><PackageVersion Include=\"OzFw.Modular\" Version=\"0.6.0\" /></ItemGroup></Project>");

            var gen = Ozfw("gen", "--model", Path.Combine(dir, "organizasyon.yaml"), "--root", dir, "--only", "code", "--no-sln");
            Assert.Equal(CodeGenCli.Ok, gen.Code);
            Assert.Contains("Directory.Packages.props'a ekleyin", gen.Output);
            Assert.Contains($"<PackageVersion Include=\"OzFw.Modular.Testing\" Version=\"{ToolInfo.Version}\" />", gen.Output);
            Assert.Contains($"<PackageVersion Include=\"xunit.v3\" Version=\"{ToolInfo.PackageVersions["xunit.v3"]}\" />", gen.Output);
            Assert.DoesNotContain("Include=\"OzFw.Modular\" Version", gen.Output);   // zaten var

            Assert.Equal(CodeGenCli.UsageError, Ozfw("gen", "--model", Path.Combine(dir, "organizasyon.yaml"), "--root", dir, "--framework", "nuget").Code);
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(dir)!, recursive: true);
        }
    }
}
