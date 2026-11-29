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

        private static readonly string[] Targets = { "sql", "code", "frontend" };

        private const string Usage = """
            Kullanım:
              OzFw.ScribanCodeGen --model <dosya> [--root <klasör>] [--pack <ad|klasör>] [--frontend <ad|klasör>]
                                  [--only sql,code,frontend] [--dry-run | --check] [--force] [--module <Ad>] [--schema <şema>]
                                  [--namespace <Kök>] [--api-port <port>] [--no-sln] [--export-model <dosya.json>]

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

            var moduleKey = GenerationManifest.Key(model.NamespaceRoot!, model.Module);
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
                else if (!force && HandEdited(existing, previous.GetValueOrDefault(key)) is { } reason)
                {
                    status = $"atlandı: {reason} (--force ile üzerine yazılır)";
                    skipped++;
                    drift++;
                }
                else
                {
                    status = dryRun ? "güncellenecek" : "güncellendi";
                    drift++;
                }

                if (!dryRun && (status == "yeni" || status == "güncellendi"))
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
            foreach (var orphan in previous.Keys.Where(k => !onlyGiven && !generated.Contains(k)).ToList())
            {
                if (File.Exists(Path.Combine(root, orphan)))
                {
                    output.WriteLine($"  [artık üretilmiyor] {orphan} (gerekmiyorsa silin)");
                    drift++;
                }
                hashes.Remove(orphan);
            }

            if (createdProjects.Count > 0 && CSharpLayerGenerator.SolutionTarget(pack, model) is { } target)
            {
                var (solution, folder) = target;
                var sln = Path.Combine(root, solution);
                if (options.ContainsKey("no-sln") || !File.Exists(sln))
                    output.WriteLine($"Yeni projeler sln'e eklenmedi. Elle: dotnet sln \"{solution}\" add --solution-folder {folder} <csproj>");
                else if (dryRun)
                    output.WriteLine($"  [sln'e eklenecek] {createdProjects.Count} proje → {solution} ({folder})");
                else
                    AddToSolution(sln, folder, createdProjects, output, error);
            }

            if (!dryRun && (!SameHashes(previous, hashes) || !File.Exists(Path.Combine(root, GenerationManifest.RelativePath))))
                manifest.Save(root);

            if (skipped > 0)
                error.WriteLine($"Uyarı: {skipped} dosya atlandı (yukarıdaki 'atlandı' satırları).");
            if (check)
            {
                if (drift > 0)
                {
                    error.WriteLine($"Sapma: {drift} dosya modelle uyuşmuyor. 'ozfw gen' (bu komut, --check olmadan) çalıştırın; elle değiştirilen .g dosyalarını geri alın.");
                    return Drift;
                }
                output.WriteLine("Check: üretilmiş dosyalar modelle uyumlu.");
                return Ok;
            }
            if (dryRun)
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
        private static readonly string[] GenerateValued = ["model", "root", "only", "module", "schema", "namespace", "export-model", "api-port", "pack", "frontend"];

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
