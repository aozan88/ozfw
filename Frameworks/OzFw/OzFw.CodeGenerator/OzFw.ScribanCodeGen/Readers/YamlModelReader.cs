using System.Text.RegularExpressions;
using OzFw.ScribanCodeGen.Model;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace OzFw.ScribanCodeGen.Readers
{
    /// <summary>
    /// Modül başına YAML model (docs/codegen.md, "YAML model"). Kısa yazım:
    /// <code>
    /// module: Stok
    /// pack: modular-rest
    /// dependsOn: [Organizasyon]
    /// permissions: [tanim.okuma, "fis.onay: Fiş onaylama"]
    /// aggregates:
    ///   - name: Birim
    ///     fields: { kod: string(20)!, ad: string(100)! }   # '!' zorunlu, yoksa nullable
    ///     unique: [kod]
    ///   - name: MalzemeFisi
    ///     kind: belge
    ///     fields: { tarih: date!, depoId: ref(Organizasyon.Depo)! }
    ///     lines: { name: MalzemeFisiSatiri, fields: { stokKartiId: ref(StokKarti)!, miktar: decimal(18,4)! } }
    ///     states: [Taslak, Onayli, Iptal]
    ///     commands:
    ///       - onayla: { from: Taslak, to: Onayli, permission: fis.onay, raises: MalzemeFisiOnaylandi }
    /// </code>
    /// Alan adları camelCase yazılabilir (PascalCase'e çevrilir). Bilinmeyen anahtar hata verir (yazım hatası sessizce yutulmaz).
    /// </summary>
    public sealed class YamlModelReader : IModelReader
    {
        private static readonly Regex RefShorthand = new(@"^ref\(\s*(?<ref>[^)]+?)\s*\)\s*(?<req>!)?$", RegexOptions.Compiled);

        public IReadOnlyList<string> Extensions { get; } = new[] { ".yaml", ".yml" };

        public CodeGenModel Read(string content)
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

            if (stream.Documents.Count == 0)
                throw new ModelReadException("YAML boş.");

            var root = Map(stream.Documents[0].RootNode, "kök");
            Allow(root, "kök", "module", "schema", "dbSchema", "namespace", "namespaceRoot", "pack", "frontend", "displayName", "dependsOn", "permissions",
                "events", "queries", "aggregates", "entities");

            var model = new CodeGenModel
            {
                Module = Text(root, "module") ?? "",
                DbSchema = Text(root, "schema") ?? Text(root, "dbSchema"),
                NamespaceRoot = Text(root, "namespace") ?? Text(root, "namespaceRoot"),
                Pack = Text(root, "pack"),
                Frontend = Text(root, "frontend"),
                DisplayName = Text(root, "displayName"),
                DependsOn = Get(root, "dependsOn") is { } deps ? List(deps) : null,
                Permissions = Get(root, "permissions") is { } perms ? Permissions(perms) : null,
                Queries = Get(root, "queries") is { } queries ? Seq(queries, "queries").Select(Query).ToList() : null
            };

            if (Get(root, "events") is { } events)
            {
                var e = Map(events, "events");
                Allow(e, "events", "consumes");
                if (Get(e, "consumes") is { } consumes)
                    model.Consumes = Seq(consumes, "events.consumes").Select(Consume).ToList();
            }

            var aggregates = Get(root, "aggregates") ?? Get(root, "entities");
            if (aggregates != null)
            {
                foreach (var node in Seq(aggregates, "aggregates"))
                    model.Entities.Add(Entity(Map(node, "aggregate"), isLine: false));
            }
            return model;
        }

        private static EntityModel Entity(YamlMappingNode map, bool isLine)
        {
            var name = Text(map, "name") ?? throw At(map, "aggregate için 'name' zorunlu.");
            var where = $"'{name}'";
            if (isLine)
                Allow(map, where, "name", "table", "dbSet", "description", "fields", "unique", "ui");
            else
                Allow(map, where, "name", "kind", "table", "dbSet", "route", "description", "permissions", "fields", "unique", "ui", "lines", "states", "commands",
                    "numbering", "projections");

            var entity = new EntityModel
            {
                Name = Naming.ToPascal(name),
                Kind = Text(map, "kind"),
                Table = Text(map, "table"),
                DbSetName = Text(map, "dbSet"),
                Route = Text(map, "route"),
                Description = Text(map, "description"),
                Unique = Get(map, "unique") is { } unique ? List(unique) : null,
                States = Get(map, "states") is { } states ? List(states) : null
            };

            if (Get(map, "permissions") is { } permissions)
            {
                var p = Map(permissions, $"{where} permissions");
                Allow(p, $"{where} permissions", "read", "write");
                entity.ReadPermission = Text(p, "read");
                entity.WritePermission = Text(p, "write");
            }

            if (Get(map, "fields") is { } fields)
            {
                foreach (var (key, value) in Map(fields, $"{where} fields").Children)
                    entity.Fields.Add(Field(entity, Scalar(key, "alan adı"), value));
            }

            if (Get(map, "ui") is { } ui)
            {
                var u = Map(ui, $"{where} ui");
                if (isLine)
                    Allow(u, $"{where} ui", "labels");
                else
                    Allow(u, $"{where} ui", "display", "list", "title", "item", "labels");
                entity.Ui = new UiModel
                {
                    Display = Text(u, "display") is { } d ? Naming.ToPascal(d) : null,
                    List = Get(u, "list") is { } l ? List(l).Select(Naming.ToPascal).ToList() : null,
                    Title = Text(u, "title"),
                    Item = Text(u, "item"),
                    Labels = Get(u, "labels") is { } labels
                        ? Map(labels, $"{where} ui.labels").Children.ToDictionary(kv => Naming.ToPascal(Scalar(kv.Key, "alan adı")), kv => Scalar(kv.Value, "etiket"))
                        : null
                };
            }

            if (Get(map, "lines") is { } lines)
                entity.Lines = Entity(Map(lines, $"{where} lines"), isLine: true);

            if (Get(map, "commands") is { } commands)
                entity.Commands = Seq(commands, $"{where} commands").Select(c => Command(c, where)).ToList();

            if (Get(map, "numbering") is { } numbering)
            {
                var n = Map(numbering, $"{where} numbering");
                Allow(n, $"{where} numbering", "series", "yearly", "digits", "dateField");
                entity.Numbering = new NumberingModel
                {
                    Series = Text(n, "series") ?? throw At(n, $"{where} numbering: 'series' zorunlu."),
                    Yearly = Get(n, "yearly") == null ? null : Bool(n, "yearly"),
                    Digits = Int(n, "digits"),
                    DateField = Text(n, "dateField") is { } df ? Naming.ToPascal(df) : null
                };
            }

            if (Get(map, "projections") is { } projections)
                entity.Projections = Seq(projections, $"{where} projections").Select(p => Projection(p, where)).ToList();

            entity.Unique = entity.Unique?.Select(u => string.Join("+", u.Split('+').Select(p => Naming.ToPascal(p.Trim())))).ToList();
            return entity;
        }

        private static FieldModel Field(EntityModel entity, string rawName, YamlNode value)
        {
            var name = Naming.ToPascal(rawName);
            var where = $"{entity.Name}.{name}";
            var field = new FieldModel { Name = name, Nullable = true };

            if (value is YamlScalarNode scalar)
            {
                var spec = scalar.Value?.Trim() ?? "";
                if (spec.Contains('(') != spec.Contains(')') || rawName.Contains(')'))
                    throw At(value, $"'{where}': tip yarım kalmış ('{spec}'). {{ }} içinde 'decimal(18,4)' gibi virgüllü tipleri tırnaklayın ya da blok yazım kullanın.");
                var refMatch = RefShorthand.Match(spec);
                if (refMatch.Success)
                {
                    field.Ref = refMatch.Groups["ref"].Value;
                    field.Nullable = !refMatch.Groups["req"].Success;
                }
                else
                {
                    var required = spec.EndsWith('!');
                    field.Type = required ? spec[..^1].TrimEnd() : spec;
                    field.Nullable = !required;
                    if (required && field.Type.EndsWith('?'))
                        throw At(value, $"'{where}': hem zorunlu (!) hem nullable (?) olamaz.");
                }
                if (string.IsNullOrWhiteSpace(field.Type) && field.Ref == null)
                    throw At(value, $"'{where}': tip boş.");
                return field;
            }

            var map = Map(value, where);
            Allow(map, where, "type", "ref", "required", "maxLength", "precision", "scale", "column", "dtoName", "description", "onDelete");
            field.Type = Text(map, "type") ?? "";
            field.Ref = Text(map, "ref");
            field.Nullable = !Bool(map, "required");
            field.MaxLength = Int(map, "maxLength");
            field.Precision = Int(map, "precision");
            field.Scale = Int(map, "scale");
            field.Column = Text(map, "column");
            field.DtoName = Text(map, "dtoName");
            field.Description = Text(map, "description");

            if (Text(map, "onDelete") is { } onDelete)
            {
                if (field.Ref == null)
                    throw At(map, $"'{where}': onDelete yalnızca ref alanında kullanılabilir.");
                entity.Relations.Add(new RelationModel { Target = field.Ref.Split('.')[^1], FkField = name, OnDelete = onDelete });
            }
            return field;
        }

        private static CommandModel Command(YamlNode node, string where)
        {
            var map = Map(node, $"{where} komut");
            YamlMappingNode body;
            string name;
            if (map.Children.Count == 1 && !map.Children.ContainsKey(new YamlScalarNode("name")))
            {
                var (key, value) = map.Children.First();
                name = Scalar(key, "komut adı");
                body = value is YamlScalarNode { Value: null or "" } ? new YamlMappingNode() : Map(value, $"{where} komutu '{name}'");
            }
            else
            {
                body = map;
                name = Text(map, "name") ?? throw At(map, $"{where}: komut için 'name' zorunlu.");
            }

            var cwhere = $"{where} komutu '{name}'";
            Allow(body, cwhere, "name", "from", "to", "permission", "raises", "description");
            return new CommandModel
            {
                Name = name,
                From = Get(body, "from") is { } from ? List(from) : new(),
                To = Text(body, "to") ?? throw At(body, $"{cwhere}: 'to' zorunlu."),
                Permission = Text(body, "permission"),
                Raises = Text(body, "raises"),
                Description = Text(body, "description")
            };
        }

        /// <summary>"- StokBakiye: { by: [...], sum: [...] }" ya da "- { name: StokBakiye, by: [...], sum: [...] }"</summary>
        private static ProjectionModel Projection(YamlNode node, string where)
        {
            var (name, body) = NamedItem(node, $"{where} projeksiyon");
            var pwhere = $"{where} projeksiyonu '{name}'";
            Allow(body, pwhere, "name", "by", "sum", "table", "dbSet", "route", "title");
            return new ProjectionModel
            {
                Name = name,
                By = Get(body, "by") is { } by ? List(by).Select(Naming.ToPascal).ToList() : new(),
                Sum = Get(body, "sum") is { } sum ? List(sum).Select(Naming.ToPascal).ToList() : new(),
                Table = Text(body, "table"),
                DbSetName = Text(body, "dbSet"),
                Route = Text(body, "route"),
                Title = Text(body, "title")
            };
        }

        /// <summary>"- Irsaliye.IrsaliyeOnaylandi: { handler: X }", "- Olay: Handler" ya da "- { event: ..., handler: ... }"</summary>
        private static ConsumeModel Consume(YamlNode node)
        {
            if (node is YamlMappingNode m && m.Children.Count == 1 && m.Children.First().Value is YamlScalarNode handlerScalar
                && !m.Children.ContainsKey(new YamlScalarNode("event")))
            {
                return new ConsumeModel { Event = Scalar(m.Children.First().Key, "olay"), Handler = handlerScalar.Value?.Trim() ?? "" };
            }

            var map = Map(node, "events.consumes");
            if (map.Children.ContainsKey(new YamlScalarNode("event")))
            {
                Allow(map, "events.consumes", "event", "handler");
                return new ConsumeModel { Event = Text(map, "event") ?? "", Handler = Text(map, "handler") ?? throw At(map, "events.consumes: 'handler' zorunlu.") };
            }

            var (key, value) = map.Children.Count == 1 ? map.Children.First() : throw At(map, "events.consumes öğesi 'Olay: { handler: X }' olmalı.");
            var body = Map(value, "events.consumes");
            Allow(body, "events.consumes", "handler");
            return new ConsumeModel { Event = Scalar(key, "olay"), Handler = Text(body, "handler") ?? throw At(body, "events.consumes: 'handler' zorunlu.") };
        }

        private static readonly Regex QuerySignature = new(@"^\s*(?<name>[\p{L}_][\p{L}\p{Nd}_]*)\s*\((?<params>[^)]*)\)\s*->\s*(?<ret>.+?)\s*$", RegexOptions.Compiled);

        /// <summary>"stokBakiyesi(stokKartiId: Guid, depoId: Guid) -> decimal" ya da { name, parameters: { a: Guid }, returns }</summary>
        private static QueryModel Query(YamlNode node)
        {
            if (node is YamlScalarNode s)
            {
                var match = QuerySignature.Match(s.Value ?? "");
                if (!match.Success)
                    throw At(node, $"Sorgu imzası okunamadı: '{s.Value}'. Biçim: ad(param: Tip, ...) -> DönüşTipi");
                var parameters = match.Groups["params"].Value
                    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(p =>
                    {
                        var parts = p.Split(':', 2, StringSplitOptions.TrimEntries);
                        if (parts.Length != 2)
                            throw At(node, $"Sorgu parametresi 'ad: Tip' olmalı: '{p}'.");
                        return new QueryParameterModel { Name = parts[0], Type = parts[1] };
                    }).ToList();
                return new QueryModel { Name = match.Groups["name"].Value, Parameters = parameters, Returns = match.Groups["ret"].Value };
            }

            var map = Map(node, "queries");
            if (map.Children.Keys.Any(k => (k as YamlScalarNode)?.Value?.Contains('(') == true))
                throw At(node, "Sorgu imzası ': ' içerdiği için YAML onu eşleme sandı; imzayı tırnak içine alın: - \"ad(p: Tip) -> Tip\".");
            Allow(map, "queries", "name", "parameters", "returns");
            return new QueryModel
            {
                Name = Text(map, "name") ?? throw At(map, "queries: 'name' zorunlu."),
                Parameters = Get(map, "parameters") is { } ps
                    ? Map(ps, "queries parameters").Children.Select(kv => new QueryParameterModel { Name = Scalar(kv.Key, "parametre"), Type = Scalar(kv.Value, "tip") }).ToList()
                    : new(),
                Returns = Text(map, "returns") ?? throw At(map, "queries: 'returns' zorunlu.")
            };
        }

        /// <summary>"- Ad: { ... }" ya da "- { name: Ad, ... }" biçimindeki öğe.</summary>
        private static (string Name, YamlMappingNode Body) NamedItem(YamlNode node, string where)
        {
            var map = Map(node, where);
            if (map.Children.ContainsKey(new YamlScalarNode("name")))
                return (Text(map, "name") ?? "", map);
            if (map.Children.Count != 1)
                throw At(map, $"{where}: 'Ad: {{ ... }}' ya da 'name' anahtarı bekleniyordu.");
            var (key, value) = map.Children.First();
            return (Scalar(key, $"{where} adı"), Map(value, where));
        }

        private static List<PermissionModel> Permissions(YamlNode node)
        {
            var result = new List<PermissionModel>();
            foreach (var item in Seq(node, "permissions"))
            {
                switch (item)
                {
                    case YamlScalarNode s:
                        // "fis.onay: Fiş onaylama" tırnaklı yazılırsa skaler gelir
                        var text = s.Value ?? "";
                        var colon = text.IndexOf(':');
                        result.Add(colon < 0
                            ? new PermissionModel { Code = text }
                            : new PermissionModel { Code = text[..colon], DisplayName = text[(colon + 1)..] });
                        break;
                    case YamlMappingNode m when m.Children.ContainsKey(new YamlScalarNode("code")):
                        Allow(m, "permissions", "code", "displayName");
                        result.Add(new PermissionModel { Code = Text(m, "code") ?? "", DisplayName = Text(m, "displayName") });
                        break;
                    case YamlMappingNode m when m.Children.Count == 1:
                        var (key, value) = m.Children.First();
                        result.Add(new PermissionModel { Code = Scalar(key, "izin kodu"), DisplayName = Scalar(value, "izin adı") });
                        break;
                    default:
                        throw At(item, "permissions öğesi 'kod', 'kod: Ad' ya da { code, displayName } olmalı.");
                }
            }
            return result;
        }

        // --- YAML yardımcıları ---

        private static ModelReadException At(YamlNode node, string message) => ModelReadException.At((int)node.Start.Line, message);

        private static YamlMappingNode Map(YamlNode node, string where) =>
            node as YamlMappingNode ?? throw At(node, $"{where}: eşleme (anahtar: değer) bekleniyordu.");

        private static IEnumerable<YamlNode> Seq(YamlNode node, string where) =>
            node is YamlSequenceNode seq ? seq.Children : throw At(node, $"{where}: liste bekleniyordu.");

        private static string Scalar(YamlNode node, string where) =>
            node is YamlScalarNode s ? s.Value?.Trim() ?? "" : throw At(node, $"{where}: düz değer bekleniyordu.");

        private static YamlNode? Get(YamlMappingNode map, string key) =>
            map.Children.TryGetValue(new YamlScalarNode(key), out var value) ? value : null;

        private static string? Text(YamlMappingNode map, string key) =>
            Get(map, key) is { } node ? (Scalar(node, key) is { Length: > 0 } s ? s : null) : null;

        private static bool Bool(YamlMappingNode map, string key) => Text(map, key) switch
        {
            null => false,
            var s when bool.TryParse(s, out var b) => b,
            _ => throw At(Get(map, key)!, $"'{key}' true/false olmalı.")
        };

        private static int? Int(YamlMappingNode map, string key) => Text(map, key) switch
        {
            null => null,
            var s when int.TryParse(s, out var i) => i,
            _ => throw At(Get(map, key)!, $"'{key}' tam sayı olmalı.")
        };

        /// <summary>Liste ya da tek değer ("from: Taslak").</summary>
        private static List<string> List(YamlNode node) => node switch
        {
            YamlSequenceNode seq => seq.Children.Select(c => Scalar(c, "liste öğesi")).ToList(),
            YamlScalarNode s => new List<string> { s.Value?.Trim() ?? "" },
            _ => throw At(node, "liste bekleniyordu.")
        };

        private static void Allow(YamlMappingNode map, string where, params string[] allowed)
        {
            foreach (var key in map.Children.Keys)
            {
                var name = Scalar(key, "anahtar");
                if (!allowed.Contains(name, StringComparer.Ordinal))
                    throw At(key, $"{where}: bilinmeyen anahtar '{name}'. Geçerli: {string.Join(", ", allowed)}.");
            }
        }
    }
}
