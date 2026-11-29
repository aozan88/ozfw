using System.Text.RegularExpressions;
using OzFw.ScribanCodeGen.Model;

namespace OzFw.ScribanCodeGen.Import
{
    public sealed class ImportException(string message) : Exception(message);

    public sealed record ImportOptions
    {
        /// <summary>Hedef paketin kuralları: desteklenen kind'lar, tabandan gelen (modele alınmayan) kolonlar, modüller arası ref.</summary>
        public ModelRules Rules { get; init; } = ModelRules.Classic;

        public string? PackName { get; init; }

        /// <summary>Code-first paket (modular-rest): DateTime → timestamptz. DB-first (classic-usbs): timestamp.</summary>
        public bool CodeFirst { get; init; }

        public string? NamespaceRoot { get; init; }

        /// <summary>İçe aktarılacak şemalar; null ise kullanıcı tablosu olan tüm şemalar.</summary>
        public IReadOnlyList<string>? Schemas { get; init; }
    }

    /// <summary>Bir şemadan çıkarılan taslak modül ve gözden geçirme notları.</summary>
    public sealed class ImportedModule
    {
        public required string Schema { get; init; }
        public required CodeGenModel Model { get; init; }

        /// <summary>Modül düzeyi notlar (YAML başına yorum olarak yazılır).</summary>
        public List<string> Notes { get; } = [];

        /// <summary>Varlık adı → notlar (satır varlıkları dahil).</summary>
        public Dictionary<string, List<string>> EntityNotes { get; } = new(StringComparer.Ordinal);

        public int WarningCount => Notes.Concat(EntityNotes.Values.SelectMany(n => n)).Count(n => n.StartsWith(DbModelImporter.Warning, StringComparison.Ordinal));
    }

    /// <summary>
    /// Veritabanı kataloğundan taslak modül modeli çıkarır (şema = modül). Kind tahmini:
    /// <list type="bullet">
    /// <item><c>&lt;başlık&gt;_satir(i)</c> adlı, başlığa FK'lı tablo → başlık <c>belge</c>, tablo onun satırı;</item>
    /// <item><c>ters_kaydi_id</c> kolonu ya da hareket/defter adı + tarih kolonu → <c>defter</c>;</item>
    /// <item>kolonları bir defterin alt kümesi olan (gruplama + decimal toplam) tablo → defterin projeksiyonu;</item>
    /// <item>diğerleri <c>tanim</c>.</item>
    /// </list>
    /// Taban kolonları (pakete göre) modele alınmaz. Şemada olmayan bilgiler (durumlar, komutlar, olaylar, izinler)
    /// üretilmez; taslak her zaman insan onayından geçer (fizibilite §4, §8).
    /// </summary>
    public static class DbModelImporter
    {
        public const string Warning = "UYARI: ";

        /// <summary>OzFw.Modular ve EF'in kendi tabloları: modelin parçası değildir.</summary>
        private static readonly HashSet<string> InfrastructureTables = new(StringComparer.OrdinalIgnoreCase)
        {
            "outbox_messages", "outbox_consumers", "inbox_messages", "number_series", "__ef_migrations_history", "__EFMigrationsHistory"
        };

        private static readonly string[] LineSuffixes = ["_satiri", "_satir", "_satirlari", "_kalemi", "_kalem", "_detay", "_detayi", "_line", "_lines", "_item", "_items"];

        private static readonly Regex LedgerName = new(@"(^|_)(hareket|hareketi|hareketleri|defter|defteri|ledger|journal|movement|movements|transaction|transactions)($|_)", RegexOptions.Compiled);

        private static readonly string[] DisplayCandidates = ["Ad", "Adi", "Isim", "Unvan", "Baslik", "Name", "Title", "Kod", "Code"];

        /// <summary>Taban tipinin kolonu olmayan ayrılmış adlar (navigation, hesaplanan, sistem kolonu).</summary>
        private static readonly HashSet<string> NonColumnReserved = new(StringComparer.OrdinalIgnoreCase) { "DomainEvents", "Satirlar", "Duzenlenebilir", "Xmin" };

        private enum Role { Aggregate, Line, Projection }

        public static IReadOnlyList<ImportedModule> Import(DbCatalog catalog, ImportOptions options)
        {
            var all = catalog.Tables.Where(t => !InfrastructureTables.Contains(t.Name)).ToList();
            var available = all.Select(t => t.Schema).Distinct().OrderBy(s => s, StringComparer.Ordinal).ToList();
            var schemas = options.Schemas?.Count > 0 ? options.Schemas.ToList() : available;

            var missing = schemas.Where(s => !available.Contains(s)).ToList();
            if (missing.Count > 0)
                throw new ImportException($"Şemada kullanıcı tablosu bulunamadı: {string.Join(", ", missing)}. Mevcut: {(available.Count > 0 ? string.Join(", ", available) : "(yok)")}.");

            return schemas.Select(s => new SchemaImport(s, all, catalog.Tables, options).Run()).ToList();
        }

        /// <summary>Tablo/şema adı → C# adı; türetilen snake_case orijinali vermiyorsa orijinal ad saklanır (birebir, büyük/küçük harf dahil).</summary>
        internal static (string Name, string? DbName) Name(string raw)
        {
            var name = Naming.ToPascal(raw);
            return (name, Naming.ToSnake(name) == raw ? null : raw);
        }

        private sealed class SchemaImport(string schema, List<DbTable> all, IReadOnlyList<DbTable> everything, ImportOptions options)
        {
            private readonly ModelRules _rules = options.Rules;
            private readonly List<DbTable> _own = all.Where(t => t.Schema == schema).OrderBy(t => t.Name, StringComparer.Ordinal).ToList();
            private readonly Dictionary<DbTable, (DbTable Header, DbForeignKey Fk)> _lineOf = new();
            private readonly Dictionary<DbTable, string> _ledgers = new();
            private readonly Dictionary<DbTable, DbTable> _projectionOf = new();
            private ImportedModule _result = null!;

            public ImportedModule Run()
            {
                var (module, _) = Name(schema);
                var model = new CodeGenModel
                {
                    Module = module,
                    DbSchema = Naming.ToSnake(module) == schema ? null : schema,
                    NamespaceRoot = options.NamespaceRoot,
                    Pack = options.PackName
                };
                _result = new ImportedModule { Schema = schema, Model = model };

                var skipped = everything.Where(t => t.Schema == schema && InfrastructureTables.Contains(t.Name)).Select(t => t.Name).ToList();
                if (skipped.Count > 0)
                    _result.Notes.Add($"Altyapı tabloları atlandı: {string.Join(", ", skipped)}.");

                DetectLines();
                DetectLedgers();
                DetectProjections();

                foreach (var table in _own.Where(t => !_lineOf.ContainsKey(t) && !_projectionOf.ContainsKey(t)))
                    model.Entities.Add(Aggregate(table));

                if (model.DependsOn is { Count: > 0 })
                    model.DependsOn.Sort(StringComparer.Ordinal);
                return _result;
            }

            // --- Kind tahmini ---

            private void DetectLines()
            {
                if (!_rules.Kinds.Contains(EntityKinds.Belge))
                    return;

                foreach (var table in _own)
                {
                    foreach (var fk in table.ForeignKeys.Where(f => f.Columns.Count == 1 && f.RefSchema == schema && f.RefTable != table.Name))
                    {
                        var header = _own.FirstOrDefault(h => h.Name == fk.RefTable);
                        if (header != null && LineSuffixes.Any(s => table.Name == header.Name + s))
                        {
                            _lineOf[table] = (header, fk);
                            break;
                        }
                    }
                }

                // Satırın satırı olmaz; bir belgenin tek satır varlığı vardır
                foreach (var line in _lineOf.Keys.Where(l => _lineOf.ContainsKey(_lineOf[l].Header)).ToList())
                    _lineOf.Remove(line);
                foreach (var group in _lineOf.GroupBy(kv => kv.Value.Header).Where(g => g.Count() > 1).ToList())
                {
                    var keep = group.OrderBy(kv => kv.Key.Name, StringComparer.Ordinal).First().Key;
                    foreach (var extra in group.Select(kv => kv.Key).Where(t => t != keep))
                    {
                        _lineOf.Remove(extra);
                        Note(Name(extra.Name).Name, $"{Warning}'{group.Key.Name}' için ikinci satır tablosu; belge tek satır varlığı taşır, ayrı tanım olarak alındı.");
                    }
                }
            }

            private void DetectLedgers()
            {
                if (!_rules.Kinds.Contains(EntityKinds.Defter))
                    return;

                var headers = _lineOf.Values.Select(v => v.Header).ToHashSet();
                foreach (var table in _own.Where(t => !_lineOf.ContainsKey(t) && !headers.Contains(t)))
                {
                    if (table.Column("ters_kaydi_id") != null)
                        _ledgers[table] = "'ters_kaydi_id' kolonu (ters kayıt bağlantısı)";
                    else if (LedgerName.IsMatch(table.Name) && table.Columns.Any(c => !IsBaseColumn(c.Name) && IsDateType(c.DataType)))
                        _ledgers[table] = $"ad '{table.Name}' hareket/defter tablosu gibi ve tarih kolonu var (tahmin)";
                }
            }

            private void DetectProjections()
            {
                var referenced = everything.SelectMany(t => t.ForeignKeys).Select(f => (f.RefSchema, f.RefTable)).ToHashSet();
                var headers = _lineOf.Values.Select(v => v.Header).ToHashSet();

                foreach (var table in _own.Where(t => !_lineOf.ContainsKey(t) && !headers.Contains(t) && !_ledgers.ContainsKey(t)
                                                      && !referenced.Contains((schema, t.Name))))
                {
                    var columns = table.Columns.Where(c => !IsBaseColumn(c.Name) && !table.PrimaryKey.Contains(c.Name)).ToList();
                    if (columns.Count < 2)
                        continue;

                    var ledger = _ledgers.Keys.FirstOrDefault(l => columns.All(c => l.Column(c.Name) is { } lc && lc.DataType == c.DataType)
                                                                   && columns.Any(c => IsNumeric(c.DataType)) && columns.Any(c => !IsNumeric(c.DataType)));
                    if (ledger != null)
                        _projectionOf[table] = ledger;
                }
            }

            // --- Varlıklar ---

            private EntityModel Aggregate(DbTable table)
            {
                var entity = Entity(table, Role.Aggregate, out var stripped);
                var name = entity.Name;
                var columnNotes = _result.EntityNotes.GetValueOrDefault(name)?.Count ?? 0;

                var line = _lineOf.FirstOrDefault(kv => kv.Value.Header == table).Key;
                if (line != null)
                {
                    entity.Kind = EntityKinds.Belge;
                    entity.Lines = Entity(line, Role.Line, out _, header: entity);
                    Note(name, $"kind: belge — '{line.Name}' satır tablosu ({_lineOf[line].Fk.Columns[0]} → {table.Name}).");
                    Numbering(entity, stripped);
                    if (entity.Fields.Any(f => f.Name == "Durum"))
                        Note(name, "'durum' kolonu alan olarak alındı. states yazınca bu alanı silin (Durum states'ten üretilir; değerler şemada yok).");
                    Note(name, "TODO: durumlar ve komutlar şemadan çıkarılamaz. Örnek:");
                    Note(name, "  states: [Taslak, Onayli, Iptal]");
                    Note(name, "  commands:");
                    Note(name, "    - onayla: { from: Taslak, to: Onayli, raises: " + name + "Onaylandi }");
                }
                else if (_ledgers.TryGetValue(table, out var reason))
                {
                    entity.Kind = EntityKinds.Defter;
                    Note(name, $"kind: defter — {reason}.");
                    foreach (var projectionTable in _projectionOf.Where(kv => kv.Value == table).Select(kv => kv.Key).OrderBy(t => t.Name, StringComparer.Ordinal))
                    {
                        entity.Projections ??= [];
                        entity.Projections.Add(Projection(projectionTable));
                        Note(name, $"Projeksiyon '{projectionTable.Name}': kolonları defterin alt kümesi (gruplama + decimal toplam).");
                    }
                }

                // Kind gerekçesi ve TODO'lar kolon notlarından önce okunur; taban kolonu bilgisi en sonda
                if (columnNotes > 0 && _result.EntityNotes[name] is { } notes && notes.Count > columnNotes)
                {
                    var kindNotes = notes.Skip(columnNotes).ToList();
                    notes.RemoveRange(columnNotes, kindNotes.Count);
                    notes.InsertRange(0, kindNotes);
                }
                MissingBaseColumns(table, entity);
                return entity;
            }

            private ProjectionModel Projection(DbTable table)
            {
                var (name, dbName) = Name(table.Name);
                var columns = table.Columns.Where(c => !IsBaseColumn(c.Name) && !table.PrimaryKey.Contains(c.Name)).ToList();
                return new ProjectionModel
                {
                    Name = name,
                    Table = dbName,
                    By = columns.Where(c => !IsNumeric(c.DataType)).Select(c => Name(c.Name).Name).ToList(),
                    Sum = columns.Where(c => IsNumeric(c.DataType)).Select(c => Name(c.Name).Name).ToList()
                };
            }

            private EntityModel Entity(DbTable table, Role role, out HashSet<string> stripped, EntityModel? header = null)
            {
                var (name, dbName) = Name(table.Name);
                var entity = new EntityModel { Name = name, Table = dbName, Description = Clean(table.Comment) };
                stripped = new HashSet<string>(StringComparer.Ordinal);

                PrimaryKey(table, entity, stripped);

                foreach (var column in table.Columns.Where(c => IsBaseColumn(c.Name)))
                {
                    stripped.Add(column.Name);
                    if (role != Role.Aggregate && column.Name != "id")
                        Note(name, $"{Warning}'{column.Name}' kolonu tabanla çakışıyor; satır varlığında bu alan yoktur, modele alınmadı.");
                }

                if (role == Role.Line && header != null)
                {
                    var (_, fk) = _lineOf[table];
                    var expected = Naming.ToSnake(header.Name) + "_id";
                    stripped.Add(fk.Columns[0]);
                    if (fk.Columns[0] != expected)
                        Note(name, $"{Warning}başlık FK kolonu '{fk.Columns[0]}'; üretilen kod '{expected}' kullanır.");
                    if (table.Column("sira") != null)
                        stripped.Add("sira");
                    else
                        Note(name, "'sira' kolonu yok; üretilen kod satır sırası için ekler.");
                }

                if (_ledgers.ContainsKey(table) && table.Column("ters_kaydi_id") != null)
                    stripped.Add("ters_kaydi_id");

                var skip = stripped;
                foreach (var column in table.Columns.Where(c => !skip.Contains(c.Name)))
                    entity.Fields.Add(Field(table, entity, column));

                Unique(table, entity, stripped);

                if (role == Role.Aggregate)
                {
                    var display = DisplayCandidates.Select(d => entity.Fields.FirstOrDefault(f => f.Name == d && f.Type == TypeMap.String)).FirstOrDefault(f => f != null);
                    if (display != null)
                        entity.Ui = new UiModel { Display = display.Name };
                }

                if (entity.Fields.Count == 0)
                    Note(name, $"{Warning}taban kolonları dışında kolon yok; model en az bir alan ister.");
                return entity;
            }

            private void PrimaryKey(DbTable table, EntityModel entity, HashSet<string> stripped)
            {
                var pk = table.PrimaryKey;
                if (pk.Count == 1 && pk[0] == "id")
                {
                    stripped.Add("id");
                    var type = table.Column("id")?.DataType;
                    if (type != "uuid")
                        Note(entity.Name, $"{Warning}birincil anahtar 'id' {type}; üretilen kod uuid (Guid) kullanır, veri taşıması gerekir.");
                    return;
                }

                if (pk.Count == 0)
                {
                    Note(entity.Name, $"{Warning}birincil anahtar yok; üretilen kod uuid 'id' ekler.");
                    return;
                }

                Note(entity.Name, $"{Warning}birincil anahtar ({string.Join(", ", pk)}) 'id' değil; üretilen kod ayrı bir uuid 'id' ekler. Kolonlar alan ve tekil anahtar olarak alındı.");
                entity.Unique ??= [];
                entity.Unique.Add(string.Join("+", pk.Select(c => Name(c).Name)));
            }

            private void Numbering(EntityModel entity, HashSet<string> stripped)
            {
                var numara = entity.Fields.FirstOrDefault(f => f.Name == "Numara" && f.Column == null && f.Type == TypeMap.String);
                if (numara == null)
                {
                    Note(entity.Name, "Belge numarası kolonu ('numara') yok. Numara serisi isterseniz: numbering: { series: XX }.");
                    return;
                }

                entity.Fields.Remove(numara);
                stripped.Add("numara");
                entity.Unique?.RemoveAll(u => u == "Numara");
                if (entity.Unique?.Count == 0)
                    entity.Unique = null;

                var date = entity.Fields.FirstOrDefault(f => !f.Nullable && f.Type is TypeMap.DateOnly or TypeMap.DateTime
                                                            && (f.Name == "Tarih" || f.Name.EndsWith("Tarihi", StringComparison.Ordinal)));
                entity.Numbering = new NumberingModel { Series = SeriesGuess(entity.Name), DateField = date?.Name };
                Note(entity.Name, $"'numara' kolonu numbering'e çevrildi; seri öneki '{entity.Numbering.Series}' tahmin, mevcut numaraların biçimine göre düzeltin.");
            }

            private void MissingBaseColumns(DbTable table, EntityModel entity)
            {
                // Defter silinmez (modular-rest'te ISoftDeletable değildir): is_deleted kolonu yoktur
                var missing = _rules.ReservedFields.Where(r => !NonColumnReserved.Contains(r))
                    .Where(r => !(entity.Kind == EntityKinds.Defter && r == "IsDeleted"))
                    .Select(Naming.ToSnake).Where(c => table.Column(c) == null).ToList();
                if (missing.Count > 0)
                    Note(entity.Name, $"Taban kolonları tabloda yok: {string.Join(", ", missing)} (ilk migration ekler).");
            }

            private FieldModel Field(DbTable table, EntityModel entity, DbColumn column)
            {
                var (name, dbName) = Name(column.Name);
                var field = new FieldModel { Name = name, Column = dbName, Nullable = column.Nullable, Description = Clean(column.Comment) };
                var where = $"'{column.Name}'";

                var mapped = MapType(column, options.CodeFirst);
                field.Type = mapped.Type;
                field.MaxLength = mapped.MaxLength;
                field.Precision = mapped.Precision;
                field.Scale = mapped.Scale;
                if (mapped.Warning != null)
                    Note(entity.Name, $"{Warning}{where}: {mapped.Warning}");
                if (column.Identity || column.Generated)
                    Note(entity.Name, $"{Warning}{where}: {(column.Identity ? "identity" : "generated")} kolon; üretilen kod bunu bilmez, değer uygulamadan yazılır.");

                var fks = table.ForeignKeys.Where(f => f.Columns.Contains(column.Name)).ToList();
                foreach (var composite in fks.Where(f => f.Columns.Count > 1))
                    Note(entity.Name, $"{Warning}{where}: bileşik FK '{composite.Name}' modele aktarılmadı.");

                var fk = fks.FirstOrDefault(f => f.Columns.Count == 1);
                if (fk != null)
                    Reference(entity, field, column, fk);
                else if (field.Type == TypeMap.Guid && column.Name.EndsWith("_id", StringComparison.Ordinal))
                    GuessReference(entity, field, column);
                return field;
            }

            private void Reference(EntityModel entity, FieldModel field, DbColumn column, DbForeignKey fk)
            {
                var where = $"'{column.Name}'";
                var target = everything.FirstOrDefault(t => t.Schema == fk.RefSchema && t.Name == fk.RefTable);
                if (target == null || InfrastructureTables.Contains(target.Name))
                {
                    Note(entity.Name, $"{Warning}{where}: FK hedefi '{fk.RefSchema}.{fk.RefTable}' içe aktarılmıyor; Guid alan olarak alındı.");
                    return;
                }
                if (field.Type != TypeMap.Guid || fk.RefColumns.Count != 1 || fk.RefColumns[0] != "id" || target.PrimaryKey is not ["id"])
                {
                    Note(entity.Name, $"{Warning}{where}: FK '{fk.RefTable}({string.Join(", ", fk.RefColumns)})' uuid 'id' anahtarına gitmiyor; ref olarak alınmadı.");
                    return;
                }

                var targetName = Name(target.Name).Name;
                if (fk.RefSchema != schema)
                {
                    var module = Name(fk.RefSchema).Name;
                    if (!_rules.CrossModuleRefs)
                    {
                        Note(entity.Name, $"{Warning}{where}: başka şemaya FK ({fk.RefSchema}.{fk.RefTable}); '{_rules.PackName}' modüller arası ref desteklemiyor, Guid alan olarak alındı.");
                        return;
                    }
                    field.Ref = $"{module}.{targetName}";
                    DependOn(module);
                    Note(entity.Name, $"{Warning}{where}: başka şemaya FK var ({fk.RefSchema}.{fk.RefTable}). Modüller arası ref FK üretmez; migration bu FK'yı kaldırır (doğrulama Contracts üzerinden).");
                    return;
                }

                if (_lineOf.ContainsKey(target) || _projectionOf.ContainsKey(target))
                {
                    Note(entity.Name, $"{Warning}{where}: '{target.Name}' satır/projeksiyon tablosu; ona ref verilemez, Guid alan olarak alındı.");
                    return;
                }

                field.Ref = targetName;
                if (fk.OnDelete != OnDeleteActions.Restrict)
                {
                    var onDelete = fk.OnDelete;
                    if (onDelete == "setdefault")
                    {
                        Note(entity.Name, $"{Warning}{where}: ON DELETE SET DEFAULT desteklenmiyor; restrict alındı.");
                        return;
                    }
                    entity.Relations.Add(new RelationModel { Target = targetName, FkField = field.Name, OnDelete = onDelete });
                }
            }

            /// <summary>FK'sız "x_id" uuid kolonu: başka bir şemada tek "x" tablosu varsa modüller arası ref önerilir (FK üretmez).</summary>
            private void GuessReference(EntityModel entity, FieldModel field, DbColumn column)
            {
                var targetTable = column.Name[..^3];
                if (targetTable.Length == 0)
                    return;

                var same = _own.FirstOrDefault(t => t.Name == targetTable && t.PrimaryKey is ["id"]);
                if (same != null)
                {
                    Note(entity.Name, $"'{column.Name}': FK yok; ref({Name(same.Name).Name}) olabilir (ref verilirse migration FK ekler).");
                    return;
                }

                var others = all.Where(t => t.Schema != schema && t.Name == targetTable && t.PrimaryKey is ["id"]).ToList();
                if (others.Count != 1 || !_rules.CrossModuleRefs)
                    return;

                var module = Name(others[0].Schema).Name;
                field.Ref = $"{module}.{Name(others[0].Name).Name}";
                DependOn(module);
                Note(entity.Name, $"'{column.Name}': FK yok; ad eşleşmesinden ref({field.Ref}) tahmin edildi (modüller arası ref FK üretmez).");
            }

            private void Unique(DbTable table, EntityModel entity, HashSet<string> stripped)
            {
                foreach (var key in table.UniqueKeys)
                {
                    if (key.HasExpression)
                    {
                        Note(entity.Name, $"{Warning}ifadeli tekil index '{key.Name}' modele aktarılmadı.");
                        continue;
                    }
                    if (key.Columns.Any(stripped.Contains))
                        continue;   // numara, satır sırası, ters kayıt: üretici kendisi ekler

                    var spec = string.Join("+", key.Columns.Select(c => Name(c).Name));
                    entity.Unique ??= [];
                    if (!entity.Unique.Contains(spec))
                        entity.Unique.Add(spec);
                    if (key.Predicate != null && !key.Predicate.Contains("is_deleted", StringComparison.Ordinal))
                        Note(entity.Name, $"{Warning}tekil index '{key.Name}' koşulu '{key.Predicate}' modele aktarılmadı (üretici yalnızca silinmemiş kayıtları sayar).");
                }
            }

            // --- Yardımcılar ---

            private bool IsBaseColumn(string column) => !NonColumnReserved.Contains(Naming.ToPascal(column)) && _rules.IsReserved(column);

            private void DependOn(string module)
            {
                _result.Model.DependsOn ??= [];
                if (!_result.Model.DependsOn.Contains(module))
                    _result.Model.DependsOn.Add(module);
            }

            private void Note(string entity, string note)
            {
                if (!_result.EntityNotes.TryGetValue(entity, out var notes))
                    _result.EntityNotes[entity] = notes = [];
                notes.Add(note);
            }
        }

        // --- Tip eşleme ---

        public sealed record MappedType(string Type, int? MaxLength = null, int? Precision = null, int? Scale = null, string? Warning = null);

        private static readonly Regex TypeRegex = new(@"^(?<base>[a-z][a-z0-9_ ""]*?)\s*(\(\s*(?<a>\d+)\s*(,\s*(?<b>\d+)\s*)?\))?$", RegexOptions.Compiled);

        /// <summary>format_type çıktısı → modelin kanonik tipi. Desteklenmeyen tipler string alınır ve uyarı verilir.</summary>
        public static MappedType MapType(DbColumn column, bool codeFirst)
        {
            var raw = column.DataType.Trim();
            if (column.IsEnum)
                return new(TypeMap.String, Warning: $"PostgreSQL enum '{raw}'; string alındı (üretici enum'ları integer saklar, migration kolon tipini değiştirir).");
            if (raw.EndsWith("[]", StringComparison.Ordinal))
                return Unsupported(raw);

            var text = raw.ToLowerInvariant();
            if (text.StartsWith("geometry", StringComparison.Ordinal))
                return new(TypeMap.Geometry);
            if (text.StartsWith("geography", StringComparison.Ordinal))
                return new(TypeMap.Geometry, Warning: "geography; geometry olarak üretilir.");

            // "timestamp(3) with time zone": saat dilimi soneki ayrılır, kalan "ad(a,b)" biçimindedir
            string? zone = null;
            foreach (var suffix in new[] { " with time zone", " without time zone" })
            {
                if (text.EndsWith(suffix, StringComparison.Ordinal))
                {
                    zone = suffix.Trim();
                    text = text[..^suffix.Length];
                    break;
                }
            }

            var m = TypeRegex.Match(text);
            if (!m.Success)
                return Unsupported(raw);

            var baseType = m.Groups["base"].Value.Trim().Replace("\"", "");
            int? a = m.Groups["a"].Success ? int.Parse(m.Groups["a"].Value) : null;
            int? b = m.Groups["b"].Success ? int.Parse(m.Groups["b"].Value) : null;
            if (zone != null && baseType != "timestamp")
                return Unsupported(raw);

            switch (baseType)
            {
                case "character varying" or "varchar":
                    return new(TypeMap.String, MaxLength: a);
                case "character" or "char" or "bpchar":
                    return new(TypeMap.String, MaxLength: a, Warning: $"sabit uzunluklu '{raw}'; varchar olarak üretilir.");
                case "text":
                    return new(TypeMap.String);
                case "citext":
                    return new(TypeMap.String, Warning: "citext (büyük/küçük harf duyarsız); text olarak üretilir.");
                case "uuid":
                    return new(TypeMap.Guid);
                case "integer" or "int" or "int4":
                    return new(TypeMap.Int);
                case "bigint" or "int8":
                    return new(TypeMap.Long);
                case "smallint" or "int2":
                    return new(TypeMap.Short);
                case "numeric" or "decimal":
                    return new(TypeMap.Decimal, Precision: a, Scale: a.HasValue ? b ?? 0 : null);
                case "money":
                    return new(TypeMap.Decimal, Warning: "money; numeric olarak üretilir.");
                case "double precision" or "float8":
                    return new(TypeMap.Double);
                case "real" or "float4":
                    return new(TypeMap.Double, Warning: "real (float4); double precision olarak üretilir.");
                case "boolean" or "bool":
                    return new(TypeMap.Bool);
                case "timestamp" or "timestamptz":
                    var withZone = zone == "with time zone" || baseType == "timestamptz";
                    return withZone == codeFirst
                        ? new(TypeMap.DateTime)
                        : new(TypeMap.DateTime, Warning: $"'{raw}'; bu paket DateTime'ı {(codeFirst ? "timestamp with time zone" : "timestamp")} olarak üretir.");
                case "date":
                    return new(TypeMap.DateOnly);
                case "bytea":
                    return new(TypeMap.Bytes);
                default:
                    return Unsupported(raw);
            }
        }

        private static MappedType Unsupported(string raw) =>
            new(TypeMap.String, Warning: $"desteklenmeyen tip '{raw}'; string alındı, migration kolon tipini değiştirir.");

        private static bool IsNumeric(string dataType) => dataType.StartsWith("numeric", StringComparison.Ordinal) || dataType == "money";

        private static bool IsDateType(string dataType) => dataType == "date" || dataType.StartsWith("timestamp", StringComparison.Ordinal);

        /// <summary>"MalzemeFisi" → "MF", "Fatura" → "FAT".</summary>
        internal static string SeriesGuess(string entityName)
        {
            var initials = new string(entityName.Where(char.IsUpper).ToArray());
            var series = initials.Length >= 2 ? initials : entityName[..Math.Min(3, entityName.Length)];
            return series.ToUpperInvariant();
        }

        private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }
}
