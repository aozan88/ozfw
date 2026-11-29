using System.Text;
using OzFw.ScribanCodeGen.Code;
using OzFw.ScribanCodeGen.Model;

namespace OzFw.ScribanCodeGen.Cli
{
    /// <summary>
    /// <c>ozfw init</c>: yeni (ya da OzFW kullanmaya başlayan) bir çözüm için başlangıç dosyaları. Var olan dosyaya
    /// dokunmaz (<c>--force</c> hariç). Sonraki adım <c>ozfw gen</c>.
    /// </summary>
    public static class InitCli
    {
        public const string Usage = """
            Kullanım:
              ozfw init [--namespace <Kök>] [--module <Ad>] [--dir <klasör>] [--feed <klasör|url>] [--force]

              --namespace  Çözümün kök namespace'i (varsayılan: klasör adı, PascalCase)
              --module     İlk modülün adı (varsayılan: Katalog); model/<modül>.yaml örnek tanımlarla yazılır
              --dir        Hedef klasör (varsayılan: geçerli klasör)
              --feed       OzFw.* paketlerinin bulunduğu NuGet kaynağı (klasör ya da URL); nuget.config'e yazılır
              --force      Var olan dosyaların üzerine yazar

            Oluşturulanlar: ozfw.topology.yaml, model/<modül>.yaml, global.json (test: Microsoft Testing Platform),
            Directory.Build.props, Directory.Packages.props
            (merkezi paket yönetimi; OzFW ve üretilen kodun paket sürümleri), Projects/backend/<Kök>/<Kök>.sln, .gitignore
            """;

        /// <summary>Üretilen projelerin (modül, Contracts, testler, host) kullandığı paketler.</summary>
        public static readonly IReadOnlyList<string> RequiredPackages =
        [
            "OzFw.Modular.Abstractions", "OzFw.Modular", "OzFw.Modular.Testing", "OzFw.Modular.RabbitMq",
            "Microsoft.EntityFrameworkCore.Design", "Scalar.AspNetCore", "Yarp.ReverseProxy",
            "Microsoft.AspNetCore.TestHost", "Microsoft.EntityFrameworkCore.InMemory", "Microsoft.NET.Test.Sdk", "xunit.v3", "xunit.runner.visualstudio",
        ];

        public static int Run(string[] args, TextWriter output, TextWriter error)
        {
            Dictionary<string, string?> options;
            try
            {
                options = CodeGenCli.ParseArgs(args, flags: ["help", "force"], valued: ["namespace", "module", "dir", "feed"]);
            }
            catch (ArgumentException ex)
            {
                error.WriteLine(ex.Message);
                error.WriteLine(Usage);
                return CodeGenCli.UsageError;
            }
            if (options.ContainsKey("help"))
            {
                output.WriteLine(Usage);
                return CodeGenCli.Ok;
            }

            var dir = Path.GetFullPath(options.GetValueOrDefault("dir") ?? Directory.GetCurrentDirectory());
            var ns = options.GetValueOrDefault("namespace") ?? Naming.ToPascal(new DirectoryInfo(dir).Name);
            var module = Naming.ToPascal(options.GetValueOrDefault("module") ?? "Katalog");
            foreach (var (name, value) in new[] { ("namespace", ns), ("module", module) })
            {
                if (!Naming.IsIdentifier(value))
                {
                    error.WriteLine($"Geçersiz --{name}: '{value}' (harfle başlayan, harf/rakam).");
                    return CodeGenCli.UsageError;
                }
            }

            var modelFile = Naming.ToSnake(module) + ".yaml";
            var files = new List<(string Path, string Content)>
            {
                ("ozfw.topology.yaml", Topology(ns, module, modelFile)),
                ($"model/{modelFile}", Model(ns, module)),
                ("global.json", GlobalJson),
                ("Directory.Build.props", BuildProps),
                ("Directory.Packages.props", PackagesProps()),
                ($"Projects/backend/{ns}/{ns}.sln", Solution),
                (".gitignore", GitIgnore),
            };
            if (options.GetValueOrDefault("feed") is { Length: > 0 } feed)
                files.Add(("nuget.config", NugetConfig(feed)));

            output.WriteLine($"ozfw init: {ns} ({module} modülüyle) → {dir}");
            var force = options.ContainsKey("force");
            foreach (var (relative, content) in files)
            {
                var path = Path.Combine(dir, relative);
                var exists = File.Exists(path);
                if (exists && !force)
                {
                    output.WriteLine($"  [korundu] {relative}");
                    continue;
                }
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, content, new UTF8Encoding(false));
                output.WriteLine($"  [{(exists ? "güncellendi" : "yeni")}] {relative}");
            }

            output.WriteLine();
            output.WriteLine("Sonraki adımlar:");
            output.WriteLine("  ozfw gen                                                   # backend + ön yüz + host");
            output.WriteLine($"  dotnet test --solution Projects/backend/{ns}/{ns}.sln");
            output.WriteLine($"  dotnet run --project Projects/backend/{ns}/Hosts/{ns}.Hosts.Api   # PostgreSQL: appsettings.Development.json");
            output.WriteLine($"  cd Projects/frontend/{ns} && npm install && npm run dev");
            if (!files.Any(f => f.Path == "nuget.config"))
                output.WriteLine($"OzFw.* {ToolInfo.Version} paketleri nuget.org'dan gelir (iç besleme kullanmak için: ozfw init --feed <klasör|url>).");
            return CodeGenCli.Ok;
        }

        private static string Topology(string ns, string module, string modelFile) => $"""
            # Topoloji: hangi host hangi modülleri taşır. 'ozfw gen' tüm modelleri (backend + ön yüz) ve host'ları üretir.
            namespace: {ns}
            models: [model/{modelFile}]
            hosts:
              - name: Api
                port: 5000
                modules: [{module}]

            """;

        private static string Model(string ns, string module) => $"""
            # İlk modül (örnek tanımlarla). Alanları, belge/defter türlerini, durumları ve izinleri değiştirip 'ozfw gen'
            # çalıştırın. YAML yazımı: OzFW docs/codegen.md ("YAML model").
            module: {module}
            displayName: {module}
            namespace: {ns}
            pack: modular-rest
            frontend: react-prime

            permissions:
              - okuma: {module} tanımlarını görüntüle
              - yazma: {module} tanımlarını düzenle

            aggregates:
              - name: Kategori
                permissions: {"{"} read: okuma, write: yazma {"}"}
                fields:
                  kod: string(20)!
                  ad: string(100)!
                unique: [kod]
                ui: {"{"} display: ad, title: Kategoriler, item: Kategori {"}"}

              - name: Urun
                dbSet: Urunler                 # ASCII addan Türkçe çoğul "Urunlar" çıkardı; rota: /urunler
                permissions: {"{"} read: okuma, write: yazma {"}"}
                fields:
                  kod: string(30)!
                  ad: string(200)!
                  kategoriId: ref(Kategori)!
                  fiyat: decimal(18,2)!
                  aktif: bool!
                unique: [kod]
                ui:
                  display: ad
                  list: [kod, ad, kategoriId, fiyat, aktif]
                  title: Ürünler
                  item: Ürün
                  labels: {"{"} kategoriId: Kategori {"}"}

            """;

        /// <summary>Üretilen test projeleri xunit.v3 + Microsoft Testing Platform kullanır; .NET 10'da dotnet test bunu ister.</summary>
        private const string GlobalJson = """
            {
              "sdk": {
                "version": "10.0.100",
                "rollForward": "latestFeature"
              },
              "test": {
                "runner": "Microsoft.Testing.Platform"
              }
            }

            """;

        private const string BuildProps = """
            <Project>
              <!-- Tüm projeler için ortak ayarlar (üretilen proje dosyaları hedef çatıyı buradan alır). -->
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
                <ImplicitUsings>enable</ImplicitUsings>
                <Nullable>enable</Nullable>
              </PropertyGroup>
            </Project>

            """;

        private static string PackagesProps()
        {
            var sb = new StringBuilder();
            sb.AppendLine("<Project>");
            sb.AppendLine($"  <!-- Merkezi paket yönetimi: üretilen projeler sürüm yazmaz. Sürümler ozfw {ToolInfo.Version} ile uyumlu. -->");
            sb.AppendLine("  <PropertyGroup>");
            sb.AppendLine("    <ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>");
            sb.AppendLine("  </PropertyGroup>");
            sb.AppendLine("  <ItemGroup>");
            foreach (var package in RequiredPackages)
                sb.AppendLine($"    <PackageVersion Include=\"{package}\" Version=\"{ToolInfo.PackageVersions.GetValueOrDefault(package) ?? "?"}\" />");
            sb.AppendLine("  </ItemGroup>");
            sb.AppendLine("</Project>");
            return sb.ToString();
        }

        private static string NugetConfig(string feed)
        {
            var source = Directory.Exists(feed) ? Path.GetFullPath(feed) : feed;
            return $"""
                <?xml version="1.0" encoding="utf-8"?>
                <configuration>
                  <packageSources>
                    <add key="ozfw" value="{System.Security.SecurityElement.Escape(source)}" />
                    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
                  </packageSources>
                </configuration>

                """;
        }

        private const string Solution = """

            Microsoft Visual Studio Solution File, Format Version 12.00
            # Visual Studio Version 17
            VisualStudioVersion = 17.0.31903.59
            MinimumVisualStudioVersion = 10.0.40219.1
            Global
            	GlobalSection(SolutionConfigurationPlatforms) = preSolution
            		Debug|Any CPU = Debug|Any CPU
            		Release|Any CPU = Release|Any CPU
            	EndGlobalSection
            	GlobalSection(SolutionProperties) = preSolution
            		HideSolutionNode = FALSE
            	EndGlobalSection
            EndGlobal

            """;

        private const string GitIgnore = """
            bin/
            obj/
            .vs/
            TestResults/
            node_modules/
            dist/

            """;
    }
}
