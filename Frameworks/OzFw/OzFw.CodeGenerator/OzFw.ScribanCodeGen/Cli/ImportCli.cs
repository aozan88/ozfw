using System.Text;
using OzFw.ScribanCodeGen.Code;
using OzFw.ScribanCodeGen.Import;
using OzFw.ScribanCodeGen.Model;
using OzFw.ScribanCodeGen.Readers;

namespace OzFw.ScribanCodeGen.Cli
{
    /// <summary>
    /// <c>import --from-db</c>: veritabanı şemasından modül başına taslak YAML. Hiçbir zaman kod üretmez; taslak gözden
    /// geçirilip (kind, durumlar, komutlar, izinler) normal üretime (<c>--model</c>) verilir.
    /// </summary>
    public static class ImportCli
    {
        public const string Usage = """
            Kullanım:
              OzFw.ScribanCodeGen import --from-db <bağlantı | env:DEGISKEN> [--out <klasör | ->] [--schemas a,b]
                                         [--pack <ad>] [--namespace <Kök>] [--force] [--dry-run]

              --from-db    PostgreSQL bağlantı dizesi. Parolayı komut geçmişine yazmamak için env:AD ile ortam
                           değişkeninden okunabilir (ör. --from-db env:OZFW_DB)
              --out        Taslakların yazılacağı klasör (varsayılan: model). '-' verilirse standart çıktıya yazar
              --schemas    İçe aktarılacak şemalar, virgülle (varsayılan: kullanıcı tablosu olan tüm şemalar)
              --pack       Hedef paket: kuralları (taban kolonları, kind'lar, modüller arası ref) taslağı belirler.
                           Varsayılan: modular-rest
              --namespace  Taslağa yazılacak kök namespace
              --force      Var olan taslak dosyalarının üzerine yazar
              --dry-run    Dosya yazmaz; özet ve notları gösterir

            Şema = modül; dosya <out>/<şema>.yaml. Kind tahmini ve notlar yorum satırı olarak taslaktadır.
            """;

        public static int Run(string[] args, TextWriter output, TextWriter error, Func<string, DbCatalog>? readCatalog = null)
        {
            Dictionary<string, string?> options;
            try
            {
                options = CodeGenCli.ParseArgs(args,
                    flags: ["help", "force", "dry-run"],
                    valued: ["from-db", "out", "schemas", "pack", "namespace"]);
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

            var connection = options.GetValueOrDefault("from-db");
            if (string.IsNullOrWhiteSpace(connection))
            {
                error.WriteLine("'--from-db' zorunlu.");
                error.WriteLine(Usage);
                return CodeGenCli.UsageError;
            }
            if (connection.StartsWith("env:", StringComparison.Ordinal))
            {
                var variable = connection[4..];
                connection = Environment.GetEnvironmentVariable(variable);
                if (string.IsNullOrWhiteSpace(connection))
                {
                    error.WriteLine($"Ortam değişkeni '{variable}' tanımlı değil ya da boş.");
                    return CodeGenCli.UsageError;
                }
            }

            PackDefinition pack;
            try
            {
                pack = PackCatalog.Load(options.GetValueOrDefault("pack") ?? "modular-rest");
            }
            catch (ModelReadException ex)
            {
                error.WriteLine(ex.Message);
                return CodeGenCli.UsageError;
            }

            var importOptions = new ImportOptions
            {
                Rules = pack.ToModelRules(),
                PackName = pack.Name,
                CodeFirst = !pack.Sql,
                NamespaceRoot = options.GetValueOrDefault("namespace"),
                Schemas = options.GetValueOrDefault("schemas")?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            };

            var source = PostgresCatalogReader.Describe(connection);
            IReadOnlyList<ImportedModule> modules;
            try
            {
                var catalog = (readCatalog ?? PostgresCatalogReader.Read)(connection);
                output.WriteLine($"Veritabanı: {source} ({catalog.Tables.Count} tablo), paket {pack.Name}");
                modules = DbModelImporter.Import(catalog, importOptions);
            }
            catch (ImportException ex)
            {
                error.WriteLine(ex.Message);
                return CodeGenCli.ModelError;
            }
            catch (Exception ex) when (ex is Npgsql.NpgsqlException or InvalidOperationException or ArgumentException or System.Net.Sockets.SocketException)
            {
                error.WriteLine($"Veritabanı okunamadı ({source}): {ex.Message}");
                return CodeGenCli.ModelError;
            }

            var outDir = options.GetValueOrDefault("out") ?? "model";
            var toStdout = outDir == "-";
            var dryRun = options.ContainsKey("dry-run");
            var force = options.ContainsKey("force");
            var date = DateTime.Now.ToString("yyyy-MM-dd");
            var exists = 0;

            foreach (var module in modules)
            {
                var yaml = DraftYamlWriter.Write(module, $"ozfw import --from-db {source}, {date}");
                var path = Path.Combine(outDir, module.Schema + ".yaml");
                var kinds = module.Model.Entities.GroupBy(e => e.Kind ?? EntityKinds.Tanim).OrderBy(g => g.Key, StringComparer.Ordinal)
                    .Select(g => $"{g.Count()} {g.Key}");

                string status;
                if (toStdout)
                    status = "stdout";
                else if (File.Exists(path) && !force)
                {
                    status = "atlandı: dosya var (--force ile üzerine yazılır)";
                    exists++;
                }
                else if (dryRun)
                    status = File.Exists(path) ? "güncellenecek" : "yazılacak";
                else
                {
                    status = File.Exists(path) ? "güncellendi" : "yeni";
                    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
                    File.WriteAllText(path, yaml, new UTF8Encoding(false));
                }

                (toStdout ? error : output).WriteLine(
                    $"  [{status}] {(toStdout ? module.Schema + ".yaml" : path)}: {module.Model.Module}, {module.Model.Entities.Count} aggregate ({string.Join(", ", kinds)}), {module.WarningCount} uyarı");
                if (toStdout)
                    output.Write(yaml);

                // Taslak, okuyucu ve paket kurallarıyla doğrulanır; hatalar gözden geçirme listesine eklenir
                try
                {
                    ModelNormalizer.Normalize(new YamlModelReader().Read(yaml), importOptions.Rules);
                }
                catch (Exception ex) when (ex is ModelReadException or ModelValidationException)
                {
                    error.WriteLine($"    Taslak bu haliyle üretime verilemez (düzeltin): {ex.Message}");
                }
            }

            if (exists > 0)
                error.WriteLine($"Uyarı: {exists} taslak zaten var, yazılmadı.");
            if (dryRun && !toStdout)
                output.WriteLine("Dry-run: hiçbir dosya yazılmadı.");
            else if (!toStdout && exists < modules.Count)
                output.WriteLine("Sonraki adım: taslağı gözden geçirin, sonra: OzFw.ScribanCodeGen --model <taslak.yaml> --dry-run");
            return CodeGenCli.Ok;
        }
    }
}
