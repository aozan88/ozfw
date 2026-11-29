using OzFw.ScribanCodeGen.Model;
using OzFw.ScribanCodeGen.Readers;
using YamlDotNet.Core;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace OzFw.ScribanCodeGen.Code
{
    /// <summary>
    /// Şablon paketi: <c>Packs/&lt;ad&gt;/pack.yaml</c> + <c>templates/*.sbn</c>. Hangi dosyanın hangi şablonla, hangi yola
    /// üretileceğini ve paketin modelden beklediği kuralları tanımlar. Üretici kodu paketten bağımsızdır.
    /// </summary>
    public sealed class PackDefinition
    {
        public string Name { get; set; } = "";
        public string? Description { get; set; }

        /// <summary>PostgreSQL DDL hedefi (--only sql) bu pakette anlamlı mı (DB-first). Code-first paketlerde false.</summary>
        public bool Sql { get; set; }

        /// <summary>backend (varsayılan; modelin 'pack'i), frontend (modelin 'frontend'i) ya da host (topolojiden host projeleri).</summary>
        public string Target { get; set; } = "backend";

        /// <summary>Ön yüz paketinin konuşabildiği backend paketleri (ör. modular-rest). Boşsa hepsi.</summary>
        public List<string>? Requires { get; set; }

        public PackRules Rules { get; set; } = new();

        /// <summary>Yeni csproj'ların ekleneceği sln (şablon ifadesi, repo köküne göre).</summary>
        public string? Solution { get; set; }

        /// <summary>sln içindeki klasör ("Services/{{ m.Name }}").</summary>
        public string? SolutionFolder { get; set; }

        /// <summary>Sırayla hesaplanan, şablonlarda <c>v.&lt;ad&gt;</c> olarak kullanılan değişkenler (yol, namespace...).</summary>
        public OrderedDictionary<string, string> Variables { get; set; } = new();

        public List<PackOutput> Outputs { get; set; } = new();

        /// <summary>pack.yaml'ın bulunduğu klasör.</summary>
        [YamlIgnore]
        public string Directory { get; set; } = "";

        public ModelRules ToModelRules() => new()
        {
            PackName = Name,
            Kinds = Rules.Kinds ?? new List<string> { EntityKinds.Tanim },
            ReservedFields = Rules.ReservedFields ?? BaseEntityFields.All.Select(b => b.Name).ToList(),
            BaseType = Rules.BaseType ?? "BaseEntity",
            CrossModuleRefs = Rules.CrossModuleRefs,
            Plural = Rules.Plural ?? "s"
        };
    }

    public sealed class PackRules
    {
        public List<string>? Kinds { get; set; }
        public List<string>? ReservedFields { get; set; }
        public string? BaseType { get; set; }
        public bool CrossModuleRefs { get; set; }
        public string? Plural { get; set; }
    }

    public sealed class PackOutput
    {
        /// <summary>templates/ altındaki şablon adı (uzantısız).</summary>
        public string Template { get; set; } = "";

        /// <summary>Repo köküne göre hedef yol (şablon ifadesi).</summary>
        public string Path { get; set; } = "";

        /// <summary>module (bir kez) ya da entity (her aggregate için; <c>e</c> değişkeni dolu).</summary>
        public string Scope { get; set; } = "module";

        /// <summary>entity kapsamında yalnızca bu türler (tanim, belge, defter).</summary>
        public List<string>? Kinds { get; set; }

        /// <summary>Scriban koşulu; false ise dosya üretilmez (ör. "m.HasEvents").</summary>
        public string? When { get; set; }

        /// <summary>true: yalnızca yoksa oluşturulur, sonra geliştiriciye aittir. false: her üretimde yenilenir (.g dosyası).</summary>
        public bool Scaffold { get; set; }

        /// <summary>true: şablon Scriban'dan geçirilmeden olduğu gibi kopyalanır (JSX'teki {{ }} gibi sözdizimi için).</summary>
        public bool Raw { get; set; }
    }

    public static class PackCatalog
    {
        public const string DefaultPack = "classic-usbs";

        public static string PacksDirectory => System.IO.Path.Combine(AppContext.BaseDirectory, "Packs");

        private static readonly IDeserializer Yaml = new DeserializerBuilder()
            .WithNamingConvention(CamelCaseNamingConvention.Instance)
            .Build();

        private static readonly Dictionary<string, PackDefinition> Cache = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Ad (Packs/&lt;ad&gt;) ya da pack.yaml içeren bir klasör yolu.</summary>
        public static PackDefinition Load(string? nameOrPath)
        {
            nameOrPath = string.IsNullOrWhiteSpace(nameOrPath) ? DefaultPack : nameOrPath.Trim();
            lock (Cache)
            {
                if (Cache.TryGetValue(nameOrPath, out var cached))
                    return cached;

                var dir = File.Exists(System.IO.Path.Combine(nameOrPath, "pack.yaml"))
                    ? System.IO.Path.GetFullPath(nameOrPath)
                    : System.IO.Path.Combine(PacksDirectory, nameOrPath);
                var file = System.IO.Path.Combine(dir, "pack.yaml");
                if (!File.Exists(file))
                {
                    var available = System.IO.Directory.Exists(PacksDirectory)
                        ? string.Join(", ", System.IO.Directory.GetDirectories(PacksDirectory).Select(System.IO.Path.GetFileName))
                        : "(yok)";
                    throw new ModelReadException($"Paket bulunamadı: '{nameOrPath}'. Mevcut paketler: {available}.");
                }

                PackDefinition pack;
                try
                {
                    pack = Yaml.Deserialize<PackDefinition>(File.ReadAllText(file)) ?? throw new ModelReadException($"{file}: boş.");
                }
                catch (YamlException ex)
                {
                    throw new ModelReadException($"{file}: {ex.Message}");
                }

                pack.Directory = dir;
                var problems = pack.Outputs
                    .Where(o => o.Scope is not ("module" or "entity" or "consumer" or "projection" or "host" or "client") || string.IsNullOrWhiteSpace(o.Template) || string.IsNullOrWhiteSpace(o.Path))
                    .Select(o => $"'{o.Template}': template/path zorunlu, scope module, entity, consumer, projection ya da host olmalı.")
                    .ToList();
                if (pack.Target is not ("backend" or "frontend" or "host"))
                    problems.Add($"target '{pack.Target}' geçersiz (backend, frontend ya da host).");
                if (problems.Count > 0)
                    throw new ModelReadException($"{file}: " + string.Join(" ", problems));

                Cache[nameOrPath] = pack;
                return pack;
            }
        }
    }
}
