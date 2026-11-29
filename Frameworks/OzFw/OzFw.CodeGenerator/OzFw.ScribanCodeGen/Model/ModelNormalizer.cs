using System.Text.RegularExpressions;

namespace OzFw.ScribanCodeGen.Model
{
    public sealed class ModelValidationException : Exception
    {
        public IReadOnlyList<string> Errors { get; }

        public ModelValidationException(IReadOnlyList<string> errors)
            : base("Model doğrulanamadı:" + Environment.NewLine + string.Join(Environment.NewLine, errors.Select(e => "  - " + e)))
        {
            Errors = errors;
        }
    }

    /// <summary>
    /// Ham modeli (okuyucunun ürettiği) üretime hazır hale getirir: varsayılan adları doldurur,
    /// tipleri kanonik hale çevirir, eksik FK alanlarını ekler ve tüm hataları toplayıp tek seferde bildirir.
    /// Sonuç deterministiktir: aynı içerikteki modeller hangi formattan gelirse gelsin aynı çıktıyı verir.
    /// Paket kuralları (<see cref="ModelRules"/>) desteklenen türleri, ayrılmış alanları ve modüller arası referansı belirler.
    /// </summary>
    public static class ModelNormalizer
    {
        public const string DefaultNamespaceRoot = "USBS";

        private static readonly Regex PermissionRegex = new(@"^[\p{Ll}\p{Nd}_-]+(\.[\p{Ll}\p{Nd}_-]+)*$", RegexOptions.Compiled);

        public static CodeGenModel Normalize(CodeGenModel model, ModelRules? rules = null)
        {
            rules ??= ModelRules.Classic;
            var errors = new List<string>();

            model.Module = model.Module?.Trim() ?? "";
            if (!Naming.IsIdentifier(model.Module))
                errors.Add($"Modül adı geçersiz ya da boş: '{model.Module}'.");

            model.DbSchema = string.IsNullOrWhiteSpace(model.DbSchema) ? Naming.ToSnake(model.Module) : model.DbSchema.Trim();
            model.NamespaceRoot = string.IsNullOrWhiteSpace(model.NamespaceRoot) ? DefaultNamespaceRoot : model.NamespaceRoot.Trim();
            model.Pack = string.IsNullOrWhiteSpace(model.Pack) ? null : model.Pack.Trim().ToLowerInvariant();
            model.Frontend = string.IsNullOrWhiteSpace(model.Frontend) ? null : model.Frontend.Trim().ToLowerInvariant();
            model.DisplayName = string.IsNullOrWhiteSpace(model.DisplayName) ? null : model.DisplayName.Trim();

            NormalizeDependencies(model, errors);
            var permissions = NormalizePermissions(model, errors);

            if (model.Entities.Count == 0)
                errors.Add("Modelde hiç entity yok.");

            var lineEntities = model.Entities.Where(e => e.Lines != null).Select(e => e.Lines!).ToList();
            foreach (var group in model.Entities.Concat(lineEntities).GroupBy(e => e.Name?.Trim(), StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
                errors.Add($"Entity birden fazla tanımlanmış: '{group.Key}'.");

            // İlişki hedefi olabilecekler yalnızca aggregate'lerdir; satırlar kendi belgesinin içindedir
            var entityNames = new HashSet<string>(model.Entities.Select(e => e.Name?.Trim() ?? ""), StringComparer.Ordinal);
            var lineNames = new HashSet<string>(lineEntities.Select(e => e.Name?.Trim() ?? ""), StringComparer.Ordinal);

            foreach (var entity in model.Entities)
            {
                NormalizeEntity(entity, rules, errors);
                NormalizeKind(entity, rules, permissions, errors);
                NormalizeNumberingAndProjections(entity, rules, errors);
                if (entity.Lines != null)
                    NormalizeEntity(entity.Lines, rules, errors, header: entity);
            }

            var projections = model.Entities.SelectMany(e => e.Projections ?? new()).ToList();
            foreach (var clash in projections.Where(p => entityNames.Contains(p.Name) || lineNames.Contains(p.Name)))
                errors.Add($"Projeksiyon adı '{clash.Name}' bir entity adıyla çakışıyor.");
            foreach (var group in projections.GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
                errors.Add($"Projeksiyon birden fazla tanımlanmış: '{group.Key}'.");

            // Referanslar ve ilişkiler alanlar normalize edildikten sonra işlenir (FK alanı tipi kontrolü için)
            foreach (var entity in model.Entities.Concat(lineEntities))
            {
                NormalizeRefs(entity, model, rules, entityNames, lineNames, errors);
                NormalizeRelations(entity, entityNames, errors);
                NormalizeUniqueAndUi(entity, errors);
            }

            var tables = model.Entities.Concat(lineEntities).Select(e => (e.Name, e.Table))
                .Concat(projections.Select(p => (p.Name, p.Table)));
            foreach (var group in tables.GroupBy(t => t.Table, StringComparer.Ordinal).Where(g => g.Count() > 1))
                errors.Add($"Aynı tablo adına sahip entity'ler: {string.Join(", ", group.Select(t => t.Name))} → '{group.Key}'.");

            var events = model.Entities.SelectMany(e => e.Commands ?? new()).Where(c => c.Raises != null).Select(c => c.Raises!).ToList();
            foreach (var group in events.GroupBy(e => e, StringComparer.Ordinal).Where(g => g.Count() > 1))
                errors.Add($"Olay birden fazla komutta yayınlanıyor: '{group.Key}'. Her olay tek bir komuta ait olmalı.");
            foreach (var clash in events.Where(e => entityNames.Contains(e) || lineNames.Contains(e)))
                errors.Add($"Olay adı '{clash}' bir entity adıyla çakışıyor.");

            var typeNames = new HashSet<string>(entityNames.Concat(lineNames).Concat(projections.Select(p => p.Name)).Concat(events), StringComparer.Ordinal);
            NormalizeConsumes(model, rules, events, typeNames, errors);
            NormalizeQueries(model, errors);

            if (errors.Count > 0)
                throw new ModelValidationException(errors);

            // Deterministik sıra: entity'ler ada göre; alan ve ilişki sırası tanım sırasıdır
            model.Entities = model.Entities.OrderBy(e => e.Name, StringComparer.Ordinal).ToList();
            return model;
        }

        private static void NormalizeDependencies(CodeGenModel model, List<string> errors)
        {
            if (model.DependsOn == null)
                return;

            model.DependsOn = model.DependsOn.Select(d => d?.Trim() ?? "").ToList();
            foreach (var dep in model.DependsOn.Where(d => !Naming.IsIdentifier(d)))
                errors.Add($"dependsOn içinde geçersiz modül adı: '{dep}'.");
            if (model.DependsOn.Contains(model.Module, StringComparer.OrdinalIgnoreCase))
                errors.Add($"Modül kendisine bağımlı olamaz: '{model.Module}'.");
            model.DependsOn = model.DependsOn.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        private static HashSet<string> NormalizePermissions(CodeGenModel model, List<string> errors)
        {
            var codes = new HashSet<string>(StringComparer.Ordinal);
            if (model.Permissions == null)
                return codes;

            foreach (var permission in model.Permissions)
            {
                permission.Code = NormalizePermissionCode(permission.Code);
                permission.DisplayName = string.IsNullOrWhiteSpace(permission.DisplayName) ? null : permission.DisplayName.Trim();
                if (!PermissionRegex.IsMatch(permission.Code))
                    errors.Add($"İzin kodu geçersiz: '{permission.Code}' (küçük harf, rakam, '.', '-', '_'; modül adı olmadan, ör. 'kart.okuma').");
                else if (!codes.Add(permission.Code))
                    errors.Add($"İzin birden fazla tanımlanmış: '{permission.Code}'.");
            }

            foreach (var group in model.Permissions.GroupBy(p => PermissionConstName(p.Code), StringComparer.Ordinal).Where(g => g.Count() > 1))
                errors.Add($"İzinler aynı sabit adına düşüyor ({group.Key}): {string.Join(", ", group.Select(p => p.Code))}.");
            return codes;
        }

        public static string NormalizePermissionCode(string? code) => code?.Trim().ToLowerInvariant() ?? "";

        /// <summary>"kart.okuma" → "KartOkuma" (Contracts'taki sabit adı).</summary>
        public static string PermissionConstName(string code) => Naming.ToPascal(code);

        private static void NormalizeEntity(EntityModel entity, ModelRules rules, List<string> errors, EntityModel? header = null)
        {
            entity.Name = entity.Name?.Trim() ?? "";
            var where = $"'{entity.Name}'";
            if (!Naming.IsIdentifier(entity.Name))
                errors.Add($"Entity adı geçersiz: {where}.");

            entity.Table = string.IsNullOrWhiteSpace(entity.Table) ? Naming.ToSnake(entity.Name) : entity.Table.Trim();
            entity.DbSetName = string.IsNullOrWhiteSpace(entity.DbSetName) ? rules.Pluralize(entity.Name) : entity.DbSetName.Trim();
            entity.Description = string.IsNullOrWhiteSpace(entity.Description) ? null : entity.Description.Trim();
            entity.Route = string.IsNullOrWhiteSpace(entity.Route) ? null : entity.Route.Trim().Trim('/');

            // Satırın başlık FK'sı ve sıra numarası üretici tarafından eklenir
            var lineReserved = header == null ? Array.Empty<string>() : new[] { header.Name + "Id", "Sira" };

            foreach (var field in entity.Fields)
            {
                field.Name = field.Name?.Trim() ?? "";
                var fieldWhere = $"{entity.Name}.{field.Name}";

                if (!Naming.IsIdentifier(field.Name))
                    errors.Add($"Alan adı geçersiz: '{fieldWhere}'.");
                if (rules.IsReserved(field.Name) || (field.Column != null && rules.IsReserved(field.Column)))
                    errors.Add($"'{fieldWhere}' {rules.BaseType} tabanından gelen bir alanla çakışıyor; bu alanlar otomatik eklenir, modelde tanımlanmaz.");
                if (lineReserved.Contains(field.Name, StringComparer.OrdinalIgnoreCase))
                    errors.Add($"'{fieldWhere}' satıra otomatik eklenen bir alanla çakışıyor ({string.Join(", ", lineReserved)}).");

                field.Ref = string.IsNullOrWhiteSpace(field.Ref) ? null : field.Ref.Trim();
                if (field.Ref != null && string.IsNullOrWhiteSpace(field.Type))
                    field.Type = TypeMap.Guid;

                var parsed = TypeMap.Parse(field.Type);
                if (parsed == null)
                {
                    errors.Add($"'{fieldWhere}' için bilinmeyen tip: '{field.Type}'. Desteklenenler: {string.Join(", ", TypeMap.Canonicals)}.");
                }
                else
                {
                    field.Type = parsed.Canonical;
                    field.MaxLength ??= parsed.Length;
                    field.Precision ??= parsed.Precision;
                    field.Scale ??= parsed.Scale;
                    if (parsed.NullableSuffix)
                        field.Nullable = true;

                    if (field.Type != TypeMap.String && field.MaxLength.HasValue)
                        errors.Add($"'{fieldWhere}': maxLength yalnızca string alanlarda kullanılabilir.");
                    if (field.Type != TypeMap.Decimal && (field.Precision.HasValue || field.Scale.HasValue))
                        errors.Add($"'{fieldWhere}': precision/scale yalnızca decimal alanlarda kullanılabilir.");
                    if (field.Ref != null && field.Type != TypeMap.Guid)
                        errors.Add($"'{fieldWhere}': ref alanı Guid olmalı (şu an: {field.Type}).");
                }

                if (field.MaxLength is <= 0)
                    errors.Add($"'{fieldWhere}': maxLength pozitif olmalı.");
                if (field.Precision is <= 0 or > 1000)
                    errors.Add($"'{fieldWhere}': precision 1-1000 arasında olmalı.");
                if (field.Scale is < 0 || (field.Precision.HasValue && field.Scale > field.Precision))
                    errors.Add($"'{fieldWhere}': scale 0 ile precision arasında olmalı.");
                if (field.Scale.HasValue && !field.Precision.HasValue)
                    errors.Add($"'{fieldWhere}': scale verildiyse precision da verilmeli.");
                if (field.Precision.HasValue)
                    field.Scale ??= 0;
                if (field.DtoName != null && !Naming.IsIdentifier(field.DtoName.Trim()))
                    errors.Add($"'{fieldWhere}': dtoName geçersiz '{field.DtoName}'.");

                field.Column = string.IsNullOrWhiteSpace(field.Column) ? Naming.ToSnake(field.Name) : field.Column.Trim();
                field.DtoName = string.IsNullOrWhiteSpace(field.DtoName) ? null : field.DtoName.Trim();
                field.Description = string.IsNullOrWhiteSpace(field.Description) ? null : field.Description.Trim();
            }

            if (entity.Fields.Count == 0 && entity.Relations.Count == 0)
                errors.Add($"'{entity.Name}' içinde hiç alan yok (tabandan gelenler dışında en az bir alan olmalı).");
            foreach (var group in entity.Fields.GroupBy(f => f.Name, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
                errors.Add($"'{entity.Name}' içinde alan birden fazla tanımlanmış: '{group.Key}'.");
            foreach (var group in entity.Fields.GroupBy(f => f.Column, StringComparer.Ordinal).Where(g => g.Count() > 1 && g.Select(f => f.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1))
                errors.Add($"'{entity.Name}' içinde aynı kolon adına düşen alanlar: {string.Join(", ", group.Select(f => f.Name))} → '{group.Key}'.");

            if (header != null)
            {
                entity.Kind = null;
                if (entity.Lines != null || entity.States != null || entity.Commands != null || entity.ReadPermission != null || entity.WritePermission != null || entity.Route != null)
                    errors.Add($"'{entity.Name}': satır varlığında lines/states/commands/izin/route tanımlanamaz (belgeden gelir).");
            }
        }

        private static void NormalizeKind(EntityModel entity, ModelRules rules, HashSet<string> permissions, List<string> errors)
        {
            var where = $"'{entity.Name}'";
            entity.Kind = string.IsNullOrWhiteSpace(entity.Kind) ? EntityKinds.Tanim : entity.Kind.Trim().ToLowerInvariant();
            if (!EntityKinds.All.Contains(entity.Kind))
                errors.Add($"{where}: bilinmeyen kind '{entity.Kind}' ({string.Join(", ", EntityKinds.All)}).");
            else if (!rules.Kinds.Contains(entity.Kind))
                errors.Add($"{where}: kind '{entity.Kind}' '{rules.PackName}' paketinde desteklenmiyor (desteklenen: {string.Join(", ", rules.Kinds)}).");

            if (entity.Kind != EntityKinds.Belge && (entity.Lines != null || entity.States != null || entity.Commands != null))
                errors.Add($"{where}: lines, states ve commands yalnızca kind: belge için kullanılabilir.");

            entity.ReadPermission = CheckPermission(entity.ReadPermission, $"{where} okuma izni", permissions, errors);
            entity.WritePermission = CheckPermission(entity.WritePermission, $"{where} yazma izni", permissions, errors);

            if (entity.States != null)
            {
                entity.States = entity.States.Select(s => Naming.ToPascal(s?.Trim() ?? "")).ToList();
                foreach (var state in entity.States.Where(s => !Naming.IsIdentifier(s)))
                    errors.Add($"{where}: durum adı geçersiz '{state}'.");
                foreach (var group in entity.States.GroupBy(s => s, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
                    errors.Add($"{where}: durum birden fazla tanımlanmış '{group.Key}'.");
                if (entity.States.Count == 0)
                    errors.Add($"{where}: states boş olamaz (ilk durum başlangıç durumudur).");
                if (entity.Fields.Any(f => string.Equals(f.Name, "Durum", StringComparison.OrdinalIgnoreCase)))
                    errors.Add($"{where}: states tanımlıyken 'Durum' alanı tanımlanamaz (otomatik eklenir).");
            }

            if (entity.Commands == null)
                return;
            if (entity.States == null || entity.States.Count == 0)
                errors.Add($"{where}: commands için states tanımlanmalı.");

            var states = new HashSet<string>(entity.States ?? new(), StringComparer.Ordinal);
            foreach (var command in entity.Commands)
            {
                command.Name = Naming.ToPascal(command.Name?.Trim() ?? "");
                var cwhere = $"{where} komutu '{command.Name}'";
                if (!Naming.IsIdentifier(command.Name))
                    errors.Add($"{where}: komut adı geçersiz '{command.Name}'.");

                command.From = command.From.Select(s => Naming.ToPascal(s?.Trim() ?? "")).Distinct().ToList();
                command.To = Naming.ToPascal(command.To?.Trim() ?? "");
                if (command.From.Count == 0)
                    errors.Add($"{cwhere}: from boş olamaz.");
                foreach (var state in command.From.Append(command.To).Where(s => !states.Contains(s)).Distinct())
                    errors.Add($"{cwhere}: '{state}' durumu states içinde yok.");

                command.Permission = CheckPermission(command.Permission, $"{cwhere} izni", permissions, errors);
                command.Raises = string.IsNullOrWhiteSpace(command.Raises) ? null : Naming.ToPascal(command.Raises.Trim());
                if (command.Raises != null && !Naming.IsIdentifier(command.Raises))
                    errors.Add($"{cwhere}: olay adı geçersiz '{command.Raises}'.");
                command.Description = string.IsNullOrWhiteSpace(command.Description) ? null : command.Description.Trim();
            }

            foreach (var group in entity.Commands.GroupBy(c => c.Name, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
                errors.Add($"{where}: komut birden fazla tanımlanmış '{group.Key}'.");
            foreach (var reserved in entity.Commands.Where(c => c.Name is "Olustur" or "Guncelle" or "Sil" or "Listele" or "Getir"))
                errors.Add($"{where}: '{reserved.Name}' komut adı olarak kullanılamaz (CRUD uçlarıyla çakışır).");
        }

        private static readonly Regex SeriesRegex = new(@"^[\p{Lu}\p{Nd}_-]{1,20}$", RegexOptions.Compiled);

        private static void NormalizeNumberingAndProjections(EntityModel entity, ModelRules rules, List<string> errors)
        {
            var where = $"'{entity.Name}'";
            FieldModel? Field(string? name) =>
                entity.Fields.FirstOrDefault(f => string.Equals(f.Name, name?.Trim(), StringComparison.OrdinalIgnoreCase));

            if (entity.Numbering is { } numbering)
            {
                if (entity.Kind != EntityKinds.Belge)
                    errors.Add($"{where}: numbering yalnızca kind: belge için kullanılabilir.");
                numbering.Series = numbering.Series?.Trim().ToUpperInvariant() ?? "";
                if (!SeriesRegex.IsMatch(numbering.Series))
                    errors.Add($"{where}: numara serisi geçersiz '{numbering.Series}' (büyük harf/rakam, en çok 20 karakter).");
                numbering.Yearly ??= true;
                numbering.Digits ??= 6;
                if (numbering.Digits is < 1 or > 18)
                    errors.Add($"{where}: numbering.digits 1-18 arasında olmalı.");
                if (numbering.DateField != null)
                {
                    var date = Field(numbering.DateField);
                    if (date == null || date.Type is not (TypeMap.DateOnly or TypeMap.DateTime) || date.Nullable)
                        errors.Add($"{where}: numbering.dateField '{numbering.DateField}' zorunlu bir date/DateTime alanı olmalı.");
                    numbering.DateField = date?.Name ?? numbering.DateField;
                }
                if (Field("Numara") != null)
                    errors.Add($"{where}: numbering tanımlıyken 'Numara' alanı tanımlanamaz (otomatik eklenir).");
            }

            if (entity.Kind == EntityKinds.Defter && Field("TersKaydiId") != null)
                errors.Add($"{where}: 'TersKaydiId' defterde ayrılmıştır (ters kayıt bağlantısı otomatik eklenir).");

            if (entity.Projections == null)
                return;
            if (entity.Kind != EntityKinds.Defter)
                errors.Add($"{where}: projections yalnızca kind: defter için kullanılabilir.");

            foreach (var projection in entity.Projections)
            {
                projection.Name = Naming.ToPascal(projection.Name?.Trim() ?? "");
                var pwhere = $"{where} projeksiyonu '{projection.Name}'";
                if (!Naming.IsIdentifier(projection.Name))
                    errors.Add($"{where}: projeksiyon adı geçersiz '{projection.Name}'.");
                projection.Table = string.IsNullOrWhiteSpace(projection.Table) ? Naming.ToSnake(projection.Name) : projection.Table.Trim();
                projection.DbSetName = string.IsNullOrWhiteSpace(projection.DbSetName) ? rules.Pluralize(projection.Name) : projection.DbSetName.Trim();
                projection.Route = string.IsNullOrWhiteSpace(projection.Route) ? null : projection.Route.Trim().Trim('/');

                if (projection.By.Count == 0)
                    errors.Add($"{pwhere}: by boş olamaz.");
                if (projection.Sum.Count == 0)
                    errors.Add($"{pwhere}: sum boş olamaz.");

                projection.By = projection.By.Select(b =>
                {
                    var f = Field(b);
                    if (f == null)
                        errors.Add($"{pwhere}: by alanı bulunamadı '{b}'.");
                    return f?.Name ?? b;
                }).ToList();
                projection.Sum = projection.Sum.Select(s =>
                {
                    var f = Field(s);
                    if (f == null || f.Type != TypeMap.Decimal)
                        errors.Add($"{pwhere}: sum alanı '{s}' defterin decimal alanlarından biri olmalı.");
                    return f?.Name ?? s;
                }).ToList();
                foreach (var both in projection.By.Intersect(projection.Sum))
                    errors.Add($"{pwhere}: '{both}' hem by hem sum olamaz.");
            }
        }

        private static void NormalizeConsumes(CodeGenModel model, ModelRules rules, List<string> events, HashSet<string> typeNames, List<string> errors)
        {
            if (model.Consumes == null)
                return;

            foreach (var consume in model.Consumes)
            {
                consume.Handler = Naming.ToPascal(consume.Handler?.Trim() ?? "");
                var parts = (consume.Event ?? "").Split('.', StringSplitOptions.TrimEntries);
                var where = $"Tüketilen olay '{consume.Event}'";
                if (!Naming.IsIdentifier(consume.Handler))
                    errors.Add($"{where}: handler adı geçersiz '{consume.Handler}'.");
                else if (typeNames.Contains(consume.Handler))
                    errors.Add($"{where}: handler adı '{consume.Handler}' başka bir tiple çakışıyor.");
                if (parts.Length > 2 || parts.Any(p => !Naming.IsIdentifier(p)))
                {
                    errors.Add($"{where}: 'Olay' ya da 'Modul.Olay' olmalı.");
                    continue;
                }

                if (parts.Length == 2 && !string.Equals(parts[0], model.Module, StringComparison.OrdinalIgnoreCase))
                {
                    consume.Event = $"{parts[0]}.{parts[1]}";
                    if (!rules.CrossModuleRefs)
                        errors.Add($"{where}: '{rules.PackName}' paketi modüller arası olay tüketimini desteklemiyor.");
                    else if (model.DependsOn?.Contains(parts[0], StringComparer.OrdinalIgnoreCase) != true)
                        errors.Add($"{where}: '{parts[0]}' dependsOn listesinde olmalı.");
                    continue;
                }

                consume.Event = parts[^1];
                if (!events.Contains(consume.Event))
                    errors.Add($"{where}: bu modülde hiçbir komut bu olayı yayınlamıyor (raises).");
            }

            foreach (var group in model.Consumes.GroupBy(c => c.Handler, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
                errors.Add($"Handler birden fazla tanımlanmış: '{group.Key}' (her işleyici tek olay tüketir).");
        }

        private static void NormalizeQueries(CodeGenModel model, List<string> errors)
        {
            if (model.Queries == null)
                return;

            foreach (var query in model.Queries)
            {
                query.Name = Naming.ToPascal(query.Name?.Trim() ?? "");
                var where = $"Sorgu '{query.Name}'";
                if (!Naming.IsIdentifier(query.Name))
                    errors.Add($"Sorgu adı geçersiz: '{query.Name}'.");
                query.Returns = NormalizeClrType(query.Returns, $"{where} dönüş tipi", errors);
                foreach (var parameter in query.Parameters)
                {
                    parameter.Name = Naming.ToPascal(parameter.Name?.Trim() ?? "");
                    if (!Naming.IsIdentifier(parameter.Name))
                        errors.Add($"{where}: parametre adı geçersiz '{parameter.Name}'.");
                    parameter.Type = NormalizeClrType(parameter.Type, $"{where} '{parameter.Name}' parametresi", errors);
                }
                foreach (var group in query.Parameters.GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
                    errors.Add($"{where}: parametre birden fazla '{group.Key}'.");
            }

            foreach (var group in model.Queries.GroupBy(q => q.Name, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
                errors.Add($"Sorgu birden fazla tanımlanmış: '{group.Key}'.");
        }

        /// <summary>Sorgu tipleri: kanonik skaler tipler (enum/Geometry hariç), '?' ile nullable.</summary>
        private static string NormalizeClrType(string? raw, string where, List<string> errors)
        {
            var parsed = TypeMap.Parse(raw);
            if (parsed == null || TypeMap.IsEnum(parsed.Canonical) || parsed.Canonical == TypeMap.Geometry || parsed.Length != null || parsed.Precision != null)
            {
                errors.Add($"{where} geçersiz: '{raw}' (string, int, long, short, decimal, double, bool, Guid, DateTime, DateOnly, byte[]; '?' ile nullable).");
                return raw ?? "";
            }
            return parsed.Canonical + (parsed.NullableSuffix ? "?" : "");
        }

        private static string? CheckPermission(string? code, string where, HashSet<string> permissions, List<string> errors)
        {
            if (string.IsNullOrWhiteSpace(code))
                return null;
            code = NormalizePermissionCode(code);
            if (!permissions.Contains(code))
                errors.Add($"{where} '{code}' modülün permissions listesinde tanımlı değil.");
            return code;
        }

        private static void NormalizeRefs(EntityModel entity, CodeGenModel model, ModelRules rules,
            HashSet<string> entityNames, HashSet<string> lineNames, List<string> errors)
        {
            foreach (var field in entity.Fields.Where(f => f.Ref != null))
            {
                var where = $"{entity.Name}.{field.Name}";
                var parts = field.Ref!.Split('.', StringSplitOptions.TrimEntries);
                if (parts.Length > 2 || parts.Any(p => !Naming.IsIdentifier(p)))
                {
                    errors.Add($"'{where}': ref geçersiz '{field.Ref}' ('Varlik' ya da 'Modul.Varlik').");
                    continue;
                }

                if (parts.Length == 2 && !string.Equals(parts[0], model.Module, StringComparison.OrdinalIgnoreCase))
                {
                    // Modüller arası: FK yok (E7). Hedef modül Contracts'ıyla doğrulanır.
                    field.Ref = $"{parts[0]}.{parts[1]}";
                    if (!rules.CrossModuleRefs)
                        errors.Add($"'{where}': '{rules.PackName}' paketi modüller arası referansı desteklemiyor ('{field.Ref}').");
                    else if (model.DependsOn?.Contains(parts[0], StringComparer.OrdinalIgnoreCase) != true)
                        errors.Add($"'{where}': '{field.Ref}' başka bir modüle referans veriyor; '{parts[0]}' dependsOn listesinde olmalı.");
                    continue;
                }

                var target = parts[^1];
                field.Ref = target;
                if (lineNames.Contains(target))
                {
                    errors.Add($"'{where}': satır varlığına ('{target}') referans verilemez; belgenin kendisine referans verin.");
                    continue;
                }
                if (!entityNames.Contains(target))
                {
                    errors.Add($"'{where}': ref hedefi bulunamadı '{target}'.");
                    continue;
                }

                if (!entity.Relations.Any(r => string.Equals(r.FkField?.Trim(), field.Name, StringComparison.OrdinalIgnoreCase)))
                    entity.Relations.Add(new RelationModel { Target = target, FkField = field.Name });
            }
        }

        private static void NormalizeRelations(EntityModel entity, HashSet<string> entityNames, List<string> errors)
        {
            foreach (var relation in entity.Relations)
            {
                relation.Target = relation.Target?.Trim() ?? "";
                var where = $"{entity.Name} → {relation.Target}";

                if (!entityNames.Contains(relation.Target))
                {
                    errors.Add($"İlişki hedefi bulunamadı: '{where}'.");
                    continue;
                }

                relation.FkField = string.IsNullOrWhiteSpace(relation.FkField)
                    ? (string.IsNullOrWhiteSpace(relation.Name) ? relation.Target : relation.Name.Trim()) + "Id"
                    : relation.FkField.Trim();

                var onDelete = OnDeleteActions.Normalize(relation.OnDelete);
                if (onDelete == null)
                    errors.Add($"'{where}': geçersiz onDelete '{relation.OnDelete}' (restrict, cascade, setnull, noaction).");
                relation.OnDelete = onDelete ?? OnDeleteActions.Restrict;

                var fk = entity.Fields.FirstOrDefault(f => string.Equals(f.Name, relation.FkField, StringComparison.OrdinalIgnoreCase));
                if (fk == null)
                {
                    fk = new FieldModel
                    {
                        Name = relation.FkField,
                        Type = TypeMap.Guid,
                        Nullable = relation.Required == false,
                        Column = Naming.ToSnake(relation.FkField)
                    };
                    entity.Fields.Add(fk);
                }
                else
                {
                    relation.FkField = fk.Name;
                    if (fk.Type != TypeMap.Guid)
                        errors.Add($"'{entity.Name}.{fk.Name}' FK alanı Guid olmalı (şu an: {fk.Type}).");
                    if (relation.Required.HasValue && relation.Required.Value == fk.Nullable)
                        errors.Add($"'{where}': required={relation.Required.Value.ToString().ToLowerInvariant()} ama FK alanı '{fk.Name}' nullable={fk.Nullable.ToString().ToLowerInvariant()}.");
                    if (fk.Ref != null && fk.Ref != relation.Target)
                        errors.Add($"'{entity.Name}.{fk.Name}': ref '{fk.Ref}' ile ilişki hedefi '{relation.Target}' farklı.");
                }
                fk.Ref ??= relation.Target;
                relation.Required = !fk.Nullable;

                if (relation.OnDelete == OnDeleteActions.SetNull && relation.Required == true)
                    errors.Add($"'{where}': onDelete=setnull zorunlu (nullable olmayan) FK ile kullanılamaz.");

                relation.Name = string.IsNullOrWhiteSpace(relation.Name)
                    ? (relation.FkField.EndsWith("Id", StringComparison.Ordinal) && relation.FkField.Length > 2 ? relation.FkField[..^2] : relation.FkField + "Ref")
                    : relation.Name.Trim();

                if (!Naming.IsIdentifier(relation.Name))
                    errors.Add($"'{where}': navigation adı geçersiz '{relation.Name}'.");
                if (entity.Fields.Any(f => string.Equals(f.Name, relation.Name, StringComparison.OrdinalIgnoreCase)))
                    errors.Add($"'{where}': navigation adı '{relation.Name}' bir alanla çakışıyor.");
            }

            // Formatlar ilişkileri farklı sırada verebilir (Mermaid/DBML'de ayrı satırlar); FK alanının sırası esas alınır
            entity.Relations = entity.Relations
                .OrderBy(r => entity.Fields.FindIndex(f => string.Equals(f.Name, r.FkField, StringComparison.OrdinalIgnoreCase)))
                .ToList();

            foreach (var group in entity.Relations.GroupBy(r => r.FkField, StringComparer.OrdinalIgnoreCase).Where(g => g.Key != null && g.Count() > 1))
                errors.Add($"'{entity.Name}.{group.Key}' için birden fazla ilişki tanımlanmış.");
            foreach (var group in entity.Relations.GroupBy(r => r.Name, StringComparer.OrdinalIgnoreCase).Where(g => g.Key != null && g.Count() > 1))
                errors.Add($"'{entity.Name}' içinde aynı navigation adı birden fazla: '{group.Key}'.");
        }

        private static void NormalizeUniqueAndUi(EntityModel entity, List<string> errors)
        {
            string? Resolve(string? name, string where)
            {
                var field = entity.Fields.FirstOrDefault(f => string.Equals(f.Name, name?.Trim(), StringComparison.OrdinalIgnoreCase));
                if (field == null)
                    errors.Add($"'{entity.Name}' {where}: alan bulunamadı '{name}'.");
                return field?.Name;
            }

            if (entity.Unique != null)
            {
                entity.Unique = entity.Unique
                    .Select(u => string.Join("+", (u ?? "").Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                        .Select(part => Resolve(part, "unique") ?? part)))
                    .ToList();
                foreach (var empty in entity.Unique.Where(u => u.Length == 0))
                    errors.Add($"'{entity.Name}': boş unique tanımı.");
                foreach (var group in entity.Unique.GroupBy(u => u, StringComparer.Ordinal).Where(g => g.Count() > 1))
                    errors.Add($"'{entity.Name}': unique birden fazla tanımlanmış '{group.Key}'.");
            }

            if (entity.Ui != null)
            {
                entity.Ui.Display = entity.Ui.Display == null ? null : Resolve(entity.Ui.Display, "ui.display") ?? entity.Ui.Display;
                entity.Ui.List = entity.Ui.List?.Select(c => Resolve(c, "ui.list") ?? c).ToList();
                entity.Ui.Title = string.IsNullOrWhiteSpace(entity.Ui.Title) ? null : entity.Ui.Title.Trim();
                entity.Ui.Item = string.IsNullOrWhiteSpace(entity.Ui.Item) ? null : entity.Ui.Item.Trim();
                // Numara/Durum üretici alanlarıdır, komut adları düğme etiketidir; onların etiketi de verilebilir
                var commands = new HashSet<string>((entity.Commands ?? new()).Select(c => Naming.ToPascal(c.Name?.Trim() ?? "")).Concat(entity.States ?? new()), StringComparer.Ordinal);
                entity.Ui.Labels = entity.Ui.Labels?.ToDictionary(
                    kv => kv.Key is "Numara" or "Durum" || commands.Contains(kv.Key) ? kv.Key : Resolve(kv.Key, "ui.labels") ?? kv.Key,
                    kv => kv.Value.Trim());
            }
        }
    }
}
