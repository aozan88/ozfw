using System.Text;
using OzFw.ScribanCodeGen.Code;
using OzFw.ScribanCodeGen.Model;
using OzFw.ScribanCodeGen.Readers;
using OzFw.ScribanCodeGen.Sql;

namespace OzFw.ScribanCodeGen.Cli
{
    /// <summary>
    /// dotnet run --project Frameworks/OzFw/OzFw.CodeGenerator/OzFw.ScribanCodeGen -- --model &lt;dosya&gt; [seçenekler]
    /// </summary>
    public static class CodeGenCli
    {
        public const int Ok = 0;
        public const int ModelError = 1;
        public const int UsageError = 2;

        /// <summary>--check: üretilmiş dosyalar modelle uyuşmuyor ya da elle değiştirilmiş.</summary>
        public const int Drift = 3;

        private static readonly string[] Targets = { "sql", "code", "frontend", "host" };

        private const string Usage = """
            Kullanım:
              OzFw.ScribanCodeGen --model <dosya> | --topology <dosya> [--root <klasör>] [--pack <ad|klasör>] [--frontend <ad|klasör>]
                                  [--only sql,code,frontend] [--dry-run | --check] [--force] [--module <Ad>] [--schema <şema>]
                                  [--namespace <Kök>] [--api-port <port>] [--no-sln] [--export-model <dosya.json>]

              --topology      ozfw.topology.yaml: listedeki tüm modelleri (backend + ön yüz) ve host projelerini üretir
              --model         Model dosyası: .yaml/.yml (modül modeli), .json (ara model), .csv, .dbml (dbdiagram.io),
                              .mmd/.mermaid (erDiagram)
              --root          Repo kökü (varsayılan: geçerli klasör). Yollar paketten gelir (classic-usbs:
                              <root>/Projects/backend/<NamespaceRoot>/..., modular-rest: .../Modules/<Modül>/...)
              --pack          Şablon paketi: classic-usbs (varsayılan), modular-rest ya da pack.yaml içeren klasör.
                              Modeldeki 'pack' değerini geçersiz kılar
              --frontend      Ön yüz paketi (react-prime). Modeldeki 'frontend' değerini geçersiz kılar; verilmezse ön yüz üretilmez
              --only          Üretilecek hedefler, virgülle: sql, code, frontend. Varsayılan: paketlerin desteklediklerinin hepsi
              --dry-run       Dosya yazmaz; nelerin yazılacağını listeler
              --check         Dosya yazmaz; üretim güncel değilse ya da üretilmiş dosya elle değiştirilmişse 3 ile çıkar (CI)
              --force         Elle değiştirilmiş (manifest/başlık uyuşmayan) üretim dosyalarının da üzerine yazar
              --api-port      Yeni modülün HTTPS portu (HTTP = port+1). Varsayılan: 24300 (classic-usbs)
              --no-sln        Yeni oluşturulan projeleri sln'e eklemez
              --module/--schema/--namespace  Model dosyasındaki değerleri geçersiz kılar
              --export-model  Normalize edilmiş modeli JSON olarak yazar (diyagram/CSV → ara model dönüşümü)

            Üretilen dosyaların özetleri <root>/.ozfw/manifest.json'da tutulur. Model: docs/codegen.md
            Veritabanından taslak model: OzFw.ScribanCodeGen import --from-db <bağlantı> (import --help)
            """;

        public static int Run(string[] args, TextWriter? output = null, TextWriter? error = null)
        {
            if (output == null || error == null)
                Console.OutputEncoding = Encoding.UTF8;
            output ??= Console.Out;
            error ??= Console.Error;

            if (args.Length > 0 && args[0] == "import")
                return ImportCli.Run(args[1..], output, error);

            Dictionary<string, string?> options;
            try
            {
                options = ParseArgs(args, GenerateFlags, GenerateValued);
            }
            catch (ArgumentException ex)
            {
                error.WriteLine(ex.Message);
                error.WriteLine(Usage);
                return UsageError;
            }

            if (options.TryGetValue("topology", out var topologyPath) && !string.IsNullOrWhiteSpace(topologyPath))
                return options.ContainsKey("model") ? Usage2(error, "--model ve --topology birlikte verilemez.") : RunTopology(topologyPath, options, output, error);

            if (options.ContainsKey("help") || !options.TryGetValue("model", out var modelPath) || string.IsNullOrWhiteSpace(modelPath))
            {
                (options.ContainsKey("help") ? output : error).WriteLine(Usage);
                return options.ContainsKey("help") ? Ok : UsageError;
            }

            var onlyGiven = options.ContainsKey("only");
            var only = (options.GetValueOrDefault("only") ?? string.Join(",", Targets))
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(t => t.ToLowerInvariant()).ToList();
            var unknown = only.Except(Targets).ToList();
            if (unknown.Count > 0)
            {
                error.WriteLine($"Bilinmeyen hedef: {string.Join(", ", unknown)}. Desteklenenler: {string.Join(", ", Targets)}.");
                return UsageError;
            }

            if (!File.Exists(modelPath))
            {
                error.WriteLine($"Model dosyası bulunamadı: {modelPath}");
                return UsageError;
            }

            CodeGenModel model;
            PackDefinition pack;
            PackDefinition? frontend = null;
            try
            {
                model = ModelReaders.Load(modelPath, options.GetValueOrDefault("module"), options.GetValueOrDefault("schema"),
                    options.GetValueOrDefault("namespace"), options.GetValueOrDefault("pack"));
                pack = PackCatalog.Load(model.Pack);
                if (pack.Target != "backend")
                    throw new ModelReadException($"'{pack.Name}' bir ön yüz paketi; 'pack' backend paketi olmalı, ön yüz 'frontend' ile verilir.");
                if (options.GetValueOrDefault("frontend") is { Length: > 0 } frontendOption)
                    model.Frontend = frontendOption.Trim();
                if (model.Frontend != null)
                {
                    frontend = PackCatalog.Load(model.Frontend);
                    if (frontend.Target != "frontend")
                        throw new ModelReadException($"'{frontend.Name}' bir ön yüz paketi değil (target: {frontend.Target}).");
                    if (frontend.Requires is { Count: > 0 } requires && !requires.Contains(pack.Name, StringComparer.OrdinalIgnoreCase))
                        throw new ModelReadException($"'{frontend.Name}' ön yüz paketi '{pack.Name}' backend'iyle çalışmaz (desteklenen: {string.Join(", ", requires)}).");
                }
            }
            catch (Exception ex) when (ex is ModelReadException or ModelValidationException)
            {
                error.WriteLine($"{Path.GetFileName(modelPath)}: {ex.Message}");
                return ModelError;
            }

            if (only.Contains("frontend") && frontend == null)
            {
                if (onlyGiven)
                {
                    error.WriteLine("Ön yüz paketi yok: modelde 'frontend: react-prime' yazın ya da --frontend <paket> verin.");
                    return UsageError;
                }
                only.Remove("frontend");
            }

            if (only.Contains("sql") && !pack.Sql)
            {
                if (onlyGiven)
                {
                    error.WriteLine($"'{pack.Name}' paketi SQL DDL hedefini desteklemiyor (code-first; şema EF migration'larıyla yönetilir).");
                    return UsageError;
                }
                only.Remove("sql");
            }

            var check = options.ContainsKey("check");
            var dryRun = check || options.ContainsKey("dry-run");
            var root = Path.GetFullPath(options.GetValueOrDefault("root") ?? Directory.GetCurrentDirectory());
            output.WriteLine($"Model: {model.Module} ({model.Entities.Count} aggregate, şema '{model.DbSchema}', paket {pack.Name}{(frontend != null && only.Contains("frontend") ? " + " + frontend.Name : "")}) ← {Path.GetFileName(modelPath)}");

            var force = options.ContainsKey("force");
            var apiPort = CSharpLayerGenerator.DefaultApiPort;
            if (options.TryGetValue("api-port", out var portText) && (!int.TryParse(portText, out apiPort) || apiPort is < 1 or > 65534))
            {
                error.WriteLine($"Geçersiz --api-port: '{portText}'.");
                return UsageError;
            }

            var files = new List<GeneratedFile>();
            try
            {
                if (only.Contains("sql"))
                    files.AddRange(PostgresDdlGenerator.Generate(model));
                if (only.Contains("code"))
                    files.AddRange(CSharpLayerGenerator.Generate(pack, model, apiPort));
                if (only.Contains("frontend"))
                    files.AddRange(CSharpLayerGenerator.Generate(frontend!, model, apiPort));
            }
            catch (ModelValidationException ex)
            {
                error.WriteLine($"{Path.GetFileName(modelPath)}: {ex.Message}");
                return ModelError;
            }

            if (options.TryGetValue("export-model", out var exportPath) && !string.IsNullOrWhiteSpace(exportPath))
                files.Add(new GeneratedFile(Path.GetRelativePath(root, Path.GetFullPath(exportPath)), JsonModelReader.Write(model) + "\n"));

            return ApplyFiles(files, GenerationManifest.Key(model.NamespaceRoot!, model.Module), root, CSharpLayerGenerator.SolutionTarget(pack, model),
                new ApplyOptions(dryRun, check, force, onlyGiven, options.ContainsKey("no-sln")), output, error);
        }

        private static int Usage2(TextWriter error, string message)
        {
            error.WriteLine(message);
            error.WriteLine(Usage);
            return UsageError;
        }

        /// <summary>
        /// --topology: topolojideki her modeli (backend + ön yüz) üretir, sonra host projelerini (modular-host paketi).
        /// Seçenekler (--root, --only, --frontend, --dry-run, --check, --force, --no-sln) her adıma geçer.
        /// </summary>
        private static int RunTopology(string topologyPath, Dictionary<string, string?> options, TextWriter output, TextWriter error)
        {
            if (!File.Exists(topologyPath))
            {
                error.WriteLine($"Topoloji dosyası bulunamadı: {topologyPath}");
                return UsageError;
            }
            foreach (var single in new[] { "module", "schema", "namespace", "pack", "export-model", "api-port" }.Where(options.ContainsKey))
                return Usage2(error, $"--{single} tek model içindir; --topology ile kullanılamaz.");

            LoadedTopology loaded;
            try
            {
                loaded = TopologyLoader.Load(topologyPath);
            }
            catch (Exception ex) when (ex is ModelReadException or ModelValidationException)
            {
                error.WriteLine($"{Path.GetFileName(topologyPath)}: {ex.Message}");
                return ModelError;
            }

            var topology = loaded.Topology;
            output.WriteLine($"Topoloji: {loaded.Models.Count} modül, {topology.Hosts.Count} host ({string.Join("; ", topology.Hosts.Select(h => $"{h.Name}: {string.Join(", ", h.Modules)}"))}) ← {Path.GetFileName(topologyPath)}");

            var passthrough = new List<string>();
            foreach (var flag in new[] { "dry-run", "check", "force", "no-sln" }.Where(options.ContainsKey))
                passthrough.Add("--" + flag);
            foreach (var key in new[] { "root", "only", "frontend" }.Where(k => options.GetValueOrDefault(k) != null))
                passthrough.AddRange(["--" + key, options[key]!]);

            var result = Ok;
            foreach (var (path, _) in loaded.Models)
            {
                output.WriteLine();
                var code = Run(["--model", path, .. passthrough], output, error);
                if (code is ModelError or UsageError)
                    return code;
                if (code == Drift)
                    result = Drift;
            }

            var only = options.GetValueOrDefault("only")?.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (only != null && !only.Contains("host", StringComparer.OrdinalIgnoreCase))
                return result;

            var pack = PackCatalog.Load("modular-host");
            var view = TopologyView.From(loaded);
            var root = Path.GetFullPath(options.GetValueOrDefault("root") ?? Directory.GetCurrentDirectory());
            output.WriteLine();
            output.WriteLine($"Host'lar: {string.Join(", ", view.Hosts.Select(h => $"{h.ProjectName} (http://localhost:{h.Port})"))}");
            var hosts = ApplyFiles(CSharpLayerGenerator.GenerateHosts(pack, view), GenerationManifest.Key(view.NamespaceRoot, "#hosts"), root,
                CSharpLayerGenerator.SolutionTarget(pack, view),
                new ApplyOptions(options.ContainsKey("dry-run") || options.ContainsKey("check"), options.ContainsKey("check"), options.ContainsKey("force"), only != null,
                    options.ContainsKey("no-sln")),
                output, error);
            if (view.Hosts.Count > 1)
                output.WriteLine("Not: ön yüzün geliştirme proxy'si tek backend'e gider (vite.config.ts, OZFW_API); birden çok host için gateway Aşama 5b'de.");
            return hosts == Drift ? Drift : result;
        }

        internal sealed record ApplyOptions(bool DryRun, bool Check, bool Force, bool PartialTargets, bool NoSln);

        /// <summary>
        /// Üretilen dosyaları yazar (scaffold korunur, elle değiştirilen .g dosyası atlanır), manifest'i günceller, yeni
        /// projeleri sln'e ekler ve sapmayı bildirir. Modül üretimi ve topoloji (host) üretimi ortak kullanır.
        /// </summary>
        internal static int ApplyFiles(IReadOnlyList<GeneratedFile> files, string manifestKey, string root, (string Solution, string Folder)? solutionTarget,
            ApplyOptions o, TextWriter output, TextWriter error)
        {
            GenerationManifest manifest;
            try
            {
                manifest = GenerationManifest.Load(root);
            }
            catch (InvalidOperationException ex)
            {
                error.WriteLine(ex.Message);
                return UsageError;
            }

            var moduleKey = manifestKey;
            var hashes = manifest.For(moduleKey);
            var previous = new Dictionary<string, string>(hashes, StringComparer.Ordinal);
            var createdProjects = new List<string>();
            var skipped = 0;
            var drift = 0;

            foreach (var file in files)
            {
                var key = file.RelativePath.Replace('\\', '/');
                var fullPath = Path.Combine(root, file.RelativePath);
                var existing = File.Exists(fullPath) ? File.ReadAllText(fullPath) : null;
                var newHash = GenerationManifest.Hash(file.Content);

                string status;
                if (existing == null)
                {
                    status = "yeni";
                    if (!file.Scaffold) drift++;
                }
                else if (file.Scaffold)
                    status = "korundu";
                // git autocrlf checkout'ta satır sonlarını CRLF yapabilir; yalnızca içerik farkı sayılır
                else if (existing.Replace("\r\n", "\n") == file.Content.Replace("\r\n", "\n"))
                    status = "değişmedi";
                else if (!o.Force && HandEdited(existing, previous.GetValueOrDefault(key)) is { } reason)
                {
                    status = $"atlandı: {reason} (--force ile üzerine yazılır)";
                    skipped++;
                    drift++;
                }
                else
                {
                    status = o.DryRun ? "güncellenecek" : "güncellendi";
                    drift++;
                }

                if (!o.DryRun && (status == "yeni" || status == "güncellendi"))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
                    File.WriteAllText(fullPath, file.Content, new UTF8Encoding(false));
                }
                if (!file.Scaffold && !status.StartsWith("atlandı", StringComparison.Ordinal))
                    hashes[key] = newHash;
                if (status == "yeni" && file.Scaffold && file.RelativePath.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
                    createdProjects.Add(fullPath);

                output.WriteLine($"  [{status}] {key}");
            }

            // Önceki üretimde olup artık üretilmeyen dosyalar (model/paket değişti): silinmez, bildirilir.
            // --only ile hedeflerin bir kısmı üretildiyse diğer hedeflerin dosyaları yetim sayılmaz.
            var generated = new HashSet<string>(files.Select(f => f.RelativePath.Replace('\\', '/')), StringComparer.Ordinal);
            foreach (var orphan in previous.Keys.Where(k => !o.PartialTargets && !generated.Contains(k)).ToList())
            {
                if (File.Exists(Path.Combine(root, orphan)))
                {
                    output.WriteLine($"  [artık üretilmiyor] {orphan} (gerekmiyorsa silin)");
                    drift++;
                }
                hashes.Remove(orphan);
            }

            if (createdProjects.Count > 0 && solutionTarget is { } target)
            {
                var (solution, folder) = target;
                var sln = Path.Combine(root, solution);
                if (o.NoSln || !File.Exists(sln))
                    output.WriteLine($"Yeni projeler sln'e eklenmedi. Elle: dotnet sln \"{solution}\" add --solution-folder {folder} <csproj>");
                else if (o.DryRun)
                    output.WriteLine($"  [sln'e eklenecek] {createdProjects.Count} proje → {solution} ({folder})");
                else
                    AddToSolution(sln, folder, createdProjects, output, error);
            }

            if (!o.DryRun && (!SameHashes(previous, hashes) || !File.Exists(Path.Combine(root, GenerationManifest.RelativePath))))
                manifest.Save(root);

            if (skipped > 0)
                error.WriteLine($"Uyarı: {skipped} dosya atlandı (yukarıdaki 'atlandı' satırları).");
            if (o.Check)
            {
                if (drift > 0)
                {
                    error.WriteLine($"Sapma: {drift} dosya modelle uyuşmuyor. 'ozfw gen' (bu komut, --check olmadan) çalıştırın; elle değiştirilen .g dosyalarını geri alın.");
                    return Drift;
                }
                output.WriteLine("Check: üretilmiş dosyalar modelle uyumlu.");
                return Ok;
            }
            if (o.DryRun)
                output.WriteLine("Dry-run: hiçbir dosya yazılmadı.");
            return Ok;
        }

        /// <summary>
        /// Mevcut üretim dosyası elle değiştirilmiş mi: manifest kaydı varsa özet karşılaştırılır (kesin), yoksa
        /// auto-generated başlığına bakılır. Değiştirilmemişse null.
        /// </summary>
        private static string? HandEdited(string existing, string? manifestHash)
        {
            if (manifestHash != null)
                return GenerationManifest.Hash(existing) == manifestHash ? null : "son üretimden sonra elle değiştirilmiş (manifest)";
            return IsGenerated(existing) ? null : "auto-generated başlığı yok, elle düzenlenmiş olabilir";
        }

        private static bool SameHashes(Dictionary<string, string> a, SortedDictionary<string, string> b) =>
            a.Count == b.Count && a.All(kv => b.TryGetValue(kv.Key, out var v) && v == kv.Value);

        /// <summary>Dosyanın ilk satırlarında auto-generated işareti var mı (generator'ın ürettiği ve elle dokunulmamış dosya).</summary>
        private static bool IsGenerated(string content) =>
            content.AsSpan(0, Math.Min(content.Length, 300)).Contains("<auto-generated>", StringComparison.Ordinal);

        private static void AddToSolution(string sln, string solutionFolder, List<string> projects, TextWriter output, TextWriter error)
        {
            try
            {
                var slnDir = Path.GetDirectoryName(sln)!;
                var bytes = File.ReadAllBytes(sln);
                var hasBom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
                var (content, added) = SolutionFile.AddProjects(
                    File.ReadAllText(sln), solutionFolder, projects.Select(p => Path.GetRelativePath(slnDir, p)));
                if (added > 0)
                    File.WriteAllText(sln, content, new UTF8Encoding(hasBom));
                output.WriteLine($"  [sln] {added} proje {Path.GetFileName(sln)} içine eklendi ({solutionFolder}).");
            }
            catch (Exception ex)
            {
                error.WriteLine($"Projeler sln'e eklenemedi: {ex.Message}");
            }
        }

        private static readonly string[] GenerateFlags = ["dry-run", "check", "help", "force", "no-sln"];
        private static readonly string[] GenerateValued = ["model", "topology", "root", "only", "module", "schema", "namespace", "export-model", "api-port", "pack", "frontend"];

        internal static Dictionary<string, string?> ParseArgs(string[] args, IReadOnlyCollection<string> flags, IReadOnlyCollection<string> valued)
        {
            var result = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);

            for (var i = 0; i < args.Length; i++)
            {
                var arg = args[i];
                if (arg is "-h" or "/?") { result["help"] = null; continue; }
                if (!arg.StartsWith("--"))
                    throw new ArgumentException($"Beklenmeyen argüman: '{arg}'.");

                var key = arg[2..];
                string? value = null;
                var eq = key.IndexOf('=');
                if (eq >= 0) { value = key[(eq + 1)..]; key = key[..eq]; }

                if (flags.Contains(key)) { result[key] = null; continue; }
                if (!valued.Contains(key))
                    throw new ArgumentException($"Bilinmeyen seçenek: '--{key}'.");
                if (value == null)
                {
                    if (i + 1 >= args.Length || args[i + 1].StartsWith("--"))
                        throw new ArgumentException($"'--{key}' bir değer bekliyor.");
                    value = args[++i];
                }
                result[key] = value;
            }
            return result;
        }
    }
}
