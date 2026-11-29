using OzFw.ScribanCodeGen.Readers;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace OzFw.ScribanCodeGen.Model
{
    /// <summary>
    /// <c>ozfw.topology.yaml</c>: çözümün modül modelleri ve hangi host'un hangi modülleri taşıdığı. Kod değişmeden
    /// modüller tek host'ta (modüler monolit) ya da ayrı host'larda çalıştırılabilir.
    /// <code>
    /// namespace: USBS
    /// models: [organizasyon.yaml, stok.yaml]      # topoloji dosyasına göreli
    /// hosts:
    ///   - name: Api
    ///     port: 5000
    ///     modules: [Organizasyon, Stok]
    /// </code>
    /// </summary>
    public sealed class TopologyModel
    {
        public string? NamespaceRoot { get; set; }

        /// <summary>Model dosyaları (topoloji dosyasının klasörüne göreli).</summary>
        public List<string> Models { get; set; } = new();

        public List<HostModel> Hosts { get; set; } = new();

        /// <summary>Olay taşıma: inprocess (varsayılan; tek süreç) ya da rabbitmq (host'lar arası).</summary>
        public string? Transport { get; set; }

        /// <summary>Birden çok host'un önündeki gateway'in portu (host'lar 1'den fazlaysa varsayılan 5000).</summary>
        public int? GatewayPort { get; set; }
    }

    public static class Transports
    {
        public const string InProcess = "inprocess";
        public const string RabbitMq = "rabbitmq";
    }

    public sealed class HostModel
    {
        /// <summary>Host adı (PascalCase): proje <c>&lt;Kök&gt;.Hosts.&lt;Ad&gt;</c>.</summary>
        public string Name { get; set; } = "";

        /// <summary>HTTP portu (geliştirme). Verilmezse 5000'den sırayla.</summary>
        public int? Port { get; set; }

        public List<string> Modules { get; set; } = new();
    }

    /// <summary>Okunmuş ve doğrulanmış topoloji: modeller yüklenmiş, host'lar modüllere bağlanmış.</summary>
    public sealed record LoadedTopology(TopologyModel Topology, IReadOnlyList<(string Path, CodeGenModel Model)> Models);

    public static class TopologyLoader
    {
        public const int DefaultPort = 5000;

        public static LoadedTopology Load(string path)
        {
            var topology = Read(File.ReadAllText(path));
            var dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
            var errors = new List<string>();

            var models = new List<(string Path, CodeGenModel Model)>();
            foreach (var relative in topology.Models)
            {
                var modelPath = Path.Combine(dir, relative);
                if (!File.Exists(modelPath))
                {
                    errors.Add($"Model dosyası bulunamadı: '{relative}'.");
                    continue;
                }
                try
                {
                    models.Add((modelPath, ModelReaders.Load(modelPath)));
                }
                catch (Exception ex) when (ex is ModelReadException or ModelValidationException)
                {
                    errors.Add($"{relative}: {ex.Message}");
                }
            }

            if (errors.Count == 0)
                Validate(topology, models.Select(m => m.Model).ToList(), errors);
            if (errors.Count > 0)
                throw new ModelValidationException(errors);
            return new LoadedTopology(topology, models);
        }

        /// <summary>
        /// Kurallar: modül adları tekil; her modül tam bir host'ta; host adları ve portları (gateway dahil) tekil; tüm
        /// modeller aynı kök namespace'te ve modular-rest paketinde; dependsOn'daki modül başka host'taysa ona Contracts
        /// HTTP istemcisiyle ulaşılır; başka host'taki modülün olayını tüketmek <c>transport: rabbitmq</c> ister.
        /// </summary>
        public static void Validate(TopologyModel topology, IReadOnlyList<CodeGenModel> models, List<string> errors)
        {
            if (models.Count == 0)
                errors.Add("Topolojide model yok (models).");
            if (topology.Hosts.Count == 0)
                errors.Add("Topolojide host yok (hosts).");

            foreach (var group in models.GroupBy(m => m.Module, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
                errors.Add($"Modül birden fazla modelde tanımlı: '{group.Key}'.");

            var ns = topology.NamespaceRoot ?? models.FirstOrDefault()?.NamespaceRoot;
            topology.NamespaceRoot = ns;
            foreach (var model in models.Where(m => !string.Equals(m.NamespaceRoot, ns, StringComparison.Ordinal)))
                errors.Add($"'{model.Module}' modülünün namespace'i '{model.NamespaceRoot}', topolojininki '{ns}'.");
            foreach (var model in models.Where(m => m.Pack != "modular-rest"))
                errors.Add($"'{model.Module}' modülü '{model.Pack ?? "classic-usbs"}' paketinde; host'lar yalnızca modular-rest modüllerini taşır.");

            topology.Transport = string.IsNullOrWhiteSpace(topology.Transport) ? Transports.InProcess : topology.Transport.Trim().ToLowerInvariant();
            if (topology.Transport is not (Transports.InProcess or Transports.RabbitMq))
                errors.Add($"transport '{topology.Transport}' geçersiz ({Transports.InProcess}, {Transports.RabbitMq}).");
            if (topology.Hosts.Count > 1)
                topology.GatewayPort ??= DefaultPort;

            var known = models.ToDictionary(m => m.Module, StringComparer.OrdinalIgnoreCase);
            var hostOf = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var port = topology.GatewayPort is { } gateway ? gateway + 1 : DefaultPort;
            foreach (var host in topology.Hosts)
            {
                host.Name = host.Name.Trim();
                if (!Naming.IsIdentifier(host.Name))
                    errors.Add($"Host adı geçersiz: '{host.Name}'.");
                if (host.Modules.Count == 0)
                    errors.Add($"'{host.Name}' host'unda modül yok.");
                host.Port ??= port;
                port = host.Port.Value + 1;
                if (host.Port is < 1 or > 65535)
                    errors.Add($"'{host.Name}' host'unun portu geçersiz: {host.Port}.");

                host.Modules = host.Modules.Select(m => known.TryGetValue(m.Trim(), out var model) ? model.Module : m.Trim()).ToList();
                foreach (var module in host.Modules)
                {
                    if (!known.ContainsKey(module))
                        errors.Add($"'{host.Name}' host'undaki '{module}' modülünün modeli yok (models listesine ekleyin).");
                    else if (!hostOf.TryAdd(module, host.Name))
                        errors.Add($"'{module}' modülü birden fazla host'ta: {hostOf[module]}, {host.Name} (şimdilik her modül tek host'ta çalışır).");
                }
            }

            foreach (var group in topology.Hosts.GroupBy(h => h.Name, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
                errors.Add($"Host adı birden fazla: '{group.Key}'.");
            foreach (var group in topology.Hosts.GroupBy(h => h.Port).Where(g => g.Count() > 1))
                errors.Add($"Aynı portu kullanan host'lar: {string.Join(", ", group.Select(h => h.Name))} ({group.Key}).");
            if (topology.GatewayPort is { } gatewayPort && topology.Hosts.Any(h => h.Port == gatewayPort))
                errors.Add($"Gateway portu ({gatewayPort}) bir host'un portuyla aynı.");
            foreach (var model in models.Where(m => !hostOf.ContainsKey(m.Module)))
                errors.Add($"'{model.Module}' modülü hiçbir host'ta değil.");

            foreach (var model in models.Where(m => hostOf.ContainsKey(m.Module)))
            {
                foreach (var dependency in model.DependsOn ?? new())
                {
                    if (!known.ContainsKey(dependency))
                        errors.Add($"'{model.Module}' modülü '{dependency}' modülüne bağımlı ama onun modeli topolojide yok.");
                }

                // Başka host'taki modülün olayını tüketmek host'lar arası olay taşıma ister
                foreach (var consume in model.Consumes ?? new())
                {
                    var source = consume.Event.Contains('.') ? consume.Event.Split('.')[0] : model.Module;
                    if (hostOf.TryGetValue(source, out var sourceHost) && sourceHost != hostOf[model.Module] && topology.Transport != Transports.RabbitMq)
                        errors.Add($"'{model.Module}' ({hostOf[model.Module]}) '{consume.Event}' olayını tüketiyor ama olay '{sourceHost}' host'unda yayımlanıyor: " +
                                   $"host'lar arası olay için topolojiye 'transport: {Transports.RabbitMq}' yazın.");
                }
            }
        }

        public static TopologyModel Read(string content)
        {
            var stream = new YamlStream();
            try
            {
                stream.Load(new StringReader(content));
            }
            catch (YamlException ex)
            {
                throw ModelReadException.At((int)ex.Start.Line, $"YAML okunamadı: {ex.Message}");
            }
            if (stream.Documents.Count == 0 || stream.Documents[0].RootNode is not YamlMappingNode root)
                throw new ModelReadException("Topoloji boş ya da eşleme değil.");

            Allow(root, "kök", "namespace", "models", "hosts", "transport", "gateway");
            var topology = new TopologyModel
            {
                NamespaceRoot = Text(root, "namespace"),
                Transport = Text(root, "transport"),
                Models = Get(root, "models") is YamlSequenceNode models ? models.Children.Select(c => Scalar(c, "models")).ToList()
                    : throw new ModelReadException("Topolojide 'models' listesi zorunlu.")
            };
            if (Get(root, "gateway") is { } gateway)
            {
                if (gateway is not YamlMappingNode g)
                    throw ModelReadException.At((int)gateway.Start.Line, "gateway: { port: 5000 } bekleniyordu.");
                Allow(g, "gateway", "port");
                topology.GatewayPort = Text(g, "port") is { } p ? int.TryParse(p, out var gp) ? gp : throw ModelReadException.At((int)g.Start.Line, $"gateway portu sayı olmalı: '{p}'.") : null;
            }

            if (Get(root, "hosts") is not YamlSequenceNode hosts)
                throw new ModelReadException("Topolojide 'hosts' listesi zorunlu.");
            foreach (var node in hosts.Children)
            {
                if (node is not YamlMappingNode map)
                    throw ModelReadException.At((int)node.Start.Line, "host öğesi eşleme olmalı ({ name, port, modules }).");
                Allow(map, "host", "name", "port", "modules");
                topology.Hosts.Add(new HostModel
                {
                    Name = Text(map, "name") ?? throw ModelReadException.At((int)map.Start.Line, "host için 'name' zorunlu."),
                    Port = Text(map, "port") is { } p ? int.TryParse(p, out var port) ? port : throw ModelReadException.At((int)map.Start.Line, $"port sayı olmalı: '{p}'.") : null,
                    Modules = Get(map, "modules") switch
                    {
                        YamlSequenceNode seq => seq.Children.Select(c => Scalar(c, "modules")).ToList(),
                        YamlScalarNode s => [s.Value ?? ""],
                        _ => new List<string>()
                    }
                });
            }
            return topology;
        }

        private static YamlNode? Get(YamlMappingNode map, string key) =>
            map.Children.TryGetValue(new YamlScalarNode(key), out var value) ? value : null;

        private static string? Text(YamlMappingNode map, string key) =>
            Get(map, key) is YamlScalarNode { Value: { Length: > 0 } v } ? v.Trim() : null;

        private static string Scalar(YamlNode node, string where) =>
            node is YamlScalarNode s ? s.Value?.Trim() ?? "" : throw ModelReadException.At((int)node.Start.Line, $"{where}: düz değer bekleniyordu.");

        private static void Allow(YamlMappingNode map, string where, params string[] allowed)
        {
            foreach (var key in map.Children.Keys)
            {
                var name = (key as YamlScalarNode)?.Value ?? "";
                if (!allowed.Contains(name, StringComparer.Ordinal))
                    throw ModelReadException.At((int)key.Start.Line, $"{where}: bilinmeyen anahtar '{name}'. Geçerli: {string.Join(", ", allowed)}.");
            }
        }
    }
}
