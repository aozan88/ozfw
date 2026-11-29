using OzFw.ScribanCodeGen.Model;
using OzFw.ScribanCodeGen.Sql;

namespace OzFw.ScribanCodeGen.Code
{
    /// <summary>Şablonlara verilen, hesaplanmış değerleri içeren modül görünümü.</summary>
    public sealed class ModuleView
    {
        public required string Name { get; init; }
        public required string DisplayName { get; init; }
        public required string NamespaceRoot { get; init; }
        public required string DbSchema { get; init; }
        public required string ProjectPrefix { get; init; }
        public required int HttpsPort { get; init; }
        public required int HttpPort { get; init; }
        public required ModulePaths Paths { get; init; }
        public required List<EntityView> Entities { get; init; }
        public required List<BaseColumnView> BaseColumns { get; init; }
        public required List<string> DependsOn { get; init; }
        public required List<PermissionView> Permissions { get; init; }
        public required List<EventView> Events { get; init; }

        // Namespace'ler (mevcut Ortak/Sistem modülleriyle aynı düzen — classic-usbs)
        public string DomainNs => $"{NamespaceRoot}.Common.Domain";
        public string DtosNs => $"{NamespaceRoot}.Common.Dtos.{Name}Dtos";
        public string ContractNs => $"{Name}.Application.Contract";
        public string BusinessNs => $"{Name}.Application.Business";
        public string ValidationsNs => $"{Name}.Application.Validations";
        public string AppRegistrationNs => $"{Name}.Application.Registration";
        public string MappingsNs => $"{NamespaceRoot}.{Name}.Application.Mappings";
        public string PersistenceNs => $"{Name}.Data.Persistence";
        public string ConfigurationsNs => $"{Name}.Data.Persistence.Configurations";
        public string RepositoriesNs => $"{Name}.Data.Repositories";
        public string DataRegistrationNs => $"{Name}.Data.Registration";
        public string ControllersNs => $"{Name}.API.Controllers";
        public string ApiNs => $"{Name}.API";

        // modular-rest
        /// <summary>Hata kodu ve route öneki: "stok".</summary>
        public string Kebab => Naming.ToKebab(Name);
        public string RoutePrefix => "api/" + Kebab;
        public string DisplayNameLiteral => EntityView.Cs(DisplayName);
        public string DisplayNameTs => Ts.Str(DisplayName);
        public string DisplayNameSummary => EntityView.Xml(DisplayName)!;
        public string ModuleClass => Name + "Module";
        public string DbContextClass => Name + "DbContext";
        public string PermissionsClass => Name + "Permissions";
        /// <summary>C# koleksiyon ifadesi içeriği: "Organizasyon", "Settings"</summary>
        public string DependsOnLiteral => string.Join(", ", DependsOn.Select(d => $"\"{d}\""));
        public bool HasPermissions => Permissions.Count > 0;
        public bool HasEvents => Events.Count > 0;
        public List<EntityView> StatefulEntities => Entities.Where(e => e.HasStates).ToList();
        public bool HasContracts => HasEvents || StatefulEntities.Count > 0;
        public bool HasExternalRefs => Entities.Any(e => e.HasExternalRefs || (e.Lines?.HasExternalRefs ?? false));
        /// <summary>Aggregate'ler ve satır varlıkları (DbContext/konfigürasyon için).</summary>
        public List<EntityView> AllEntities => Entities.SelectMany(e => e.Lines == null ? new[] { e } : new[] { e, e.Lines }).ToList();
        public List<ProjectionView> Projections => Entities.SelectMany(e => e.Projections).ToList();
        public List<ConsumerView> Consumers { get; init; } = new();
        public bool HasConsumers => Consumers.Count > 0;
        public List<QueryView> Queries { get; init; } = new();
        public bool HasQueries => Queries.Count > 0;
        public string QueriesInterface => $"I{Name}Sorgulari";
        public string QueriesClass => $"{Name}Sorgulari";
        /// <summary>dependsOn modüllerinin Contracts projeleri (modül projesine göreli; Dependencies.g.props).</summary>
        public List<DependencyView> Dependencies => DependsOn.Select(d => new DependencyView
        {
            Module = d,
            ContractsProject = $@"..\..\{d}\{NamespaceRoot}.Modules.{d}.Contracts\{NamespaceRoot}.Modules.{d}.Contracts.csproj"
        }).ToList();

        public static ModuleView From(CodeGenModel model, int apiPort)
        {
            var root = model.NamespaceRoot!;
            var kebab = Naming.ToKebab(model.Module);
            var permissions = (model.Permissions ?? new()).Select(p => new PermissionView
            {
                Code = p.Code,
                FullCode = $"{model.Module.ToLowerInvariant()}.{p.Code}",
                ConstName = ModelNormalizer.PermissionConstName(p.Code),
                DisplayName = p.DisplayName ?? p.Code
            }).ToList();
            var constFor = permissions.ToDictionary(p => p.Code, p => p.ConstName);
            var entities = model.Entities.Select(e => EntityView.From(model, e, kebab, constFor)).ToList();

            return new ModuleView
            {
                Name = model.Module,
                DisplayName = model.DisplayName ?? model.Module,
                NamespaceRoot = root,
                DbSchema = model.DbSchema!,
                ProjectPrefix = $"{root}.{model.Module}",
                HttpsPort = apiPort,
                HttpPort = apiPort + 1,
                Paths = ModulePaths.For(root, model.Module),
                Entities = entities,
                BaseColumns = BaseEntityFields.All.Select(b => new BaseColumnView(b.Name, b.Column, b.SqlType, b.Nullable)).ToList(),
                DependsOn = model.DependsOn ?? new(),
                Permissions = permissions,
                Events = entities.SelectMany(e => e.Commands.Where(c => c.Raises != null).Select(c => new EventView
                {
                    Name = c.Raises!,
                    Aggregate = e.Name,
                    IdName = e.Name + "Id",
                    Command = c.Name,
                    Description = c.Description
                })).OrderBy(x => x.Name, StringComparer.Ordinal).ToList(),
                Consumers = (model.Consumes ?? new()).Select(c =>
                {
                    var parts = c.Event.Split('.');
                    var module = parts.Length == 2 ? parts[0] : model.Module;
                    return new ConsumerView
                    {
                        Handler = c.Handler,
                        Event = parts[^1],
                        IsLocal = parts.Length == 1,
                        EventNamespace = $"{root}.Modules.{module}.Contracts"
                    };
                }).ToList(),
                Queries = (model.Queries ?? new()).Select(q => new QueryView
                {
                    Name = q.Name,
                    ReturnType = q.Returns,
                    ParamList = string.Join(", ", q.Parameters.Select(p => $"{p.Type} {Naming.ToCamelIdentifier(p.Name)}")),
                    ParamNames = q.Parameters.Select(p => Naming.ToCamelIdentifier(p.Name)).ToList(),
                    FromQueryParams = string.Join(", ", q.Parameters.Select(p => $"[FromQuery] {p.Type} {Naming.ToCamelIdentifier(p.Name)}"))
                }).ToList()
            };
        }
    }

    public sealed class DependencyView
    {
        public required string Module { get; init; }
        public required string ContractsProject { get; init; }
    }

    public sealed class ConsumerView
    {
        public required string Handler { get; init; }
        public required string Event { get; init; }
        public required bool IsLocal { get; init; }
        public required string EventNamespace { get; init; }
    }

    public sealed class QueryView
    {
        public required string Name { get; init; }
        public required string ReturnType { get; init; }
        /// <summary>"Guid stokKartiId, Guid depoId" (CancellationToken hariç).</summary>
        public required string ParamList { get; init; }
        public string Method => Name + "Async";
        /// <summary>Uzak çağrı yolu: "stok-bakiyesi".</summary>
        public string Route => Naming.ToKebab(Name);
        /// <summary>Parametre adları (camelCase; sorgu dizesi anahtarları).</summary>
        public List<string> ParamNames { get; init; } = new();
        public string ArgList => string.Join(", ", ParamNames);
        /// <summary>[FromQuery] parametreleri: "[FromQuery] Guid stokKartiId, [FromQuery] Guid depoId".</summary>
        public string FromQueryParams { get; init; } = "";
        public string FullParamList => ParamList.Length == 0 ? "CancellationToken ct" : ParamList + ", CancellationToken ct";
        /// <summary>İstemcinin sorgu dizesi (interpolasyonlu): "?stokKartiId={Q(stokKartiId)}&amp;depoId={Q(depoId)}".</summary>
        public string ClientQueryString => ParamNames.Count == 0 ? "" : "?" + string.Join("&", ParamNames.Select(p => $"{p}={{Q({p})}}"));
    }

    public sealed class ProjectionView
    {
        public required string Name { get; init; }
        public required string Table { get; init; }
        public required string DbSetName { get; init; }
        public required string Route { get; init; }
        public required List<FieldView> By { get; init; }
        public required List<FieldView> Sum { get; init; }
        public string Var => Naming.ToCamelIdentifier(Name);
        /// <summary>"Guid stokKartiId, Guid depoId"</summary>
        public string ByParams => string.Join(", ", By.Select(f => $"{f.EntityType} {f.ParamName}"));
        /// <summary>"kayit.StokKartiId, kayit.DepoId"</summary>
        public string ByArgsKayit => string.Join(", ", By.Select(f => $"kayit.{f.Name}"));
        /// <summary>"x.StokKartiId == kayit.StokKartiId &amp;&amp; x.DepoId == kayit.DepoId"</summary>
        public string MatchKayit => string.Join(" && ", By.Select(f => $"x.{f.Name} == kayit.{f.Name}"));
        public string IndexExpression => By.Count == 1 ? $"x => x.{By[0].Name}" : $"x => new {{ {string.Join(", ", By.Select(f => "x." + f.Name))} }}";
        /// <summary>"Guid Id, Guid StokKartiId, Guid DepoId, decimal Miktar"</summary>
        public string DtoParams => string.Join(", ", new[] { "Guid Id" }
            .Concat(By.Select(f => $"{f.EntityType} {f.Name}"))
            .Concat(Sum.Select(f => $"decimal {f.Name}")));
        public string DtoArgsX => string.Join(", ", new[] { "x.Id" }.Concat(By.Concat(Sum).Select(f => $"x.{f.Name}")));
        /// <summary>Liste filtresi parametreleri: "Guid? stokKartiId, Guid? depoId"</summary>
        public string FilterParams => string.Join(", ", By.Select(f => $"{f.EntityType.TrimEnd('?')}? {f.ParamName}"));
        public string FilterArgs => string.Join(", ", By.Select(f => f.ParamName));
        public string FromQueryParams => string.Join(", ", By.Select(f => $"[FromQuery] {f.EntityType.TrimEnd('?')}? {f.ParamName}"));

        // react-prime (ön yüz)
        public string Title { get; init; } = "";
        public string? ReadPermissionCode { get; init; }
        public string TsResource => Naming.ToCamelIdentifier(DbSetName).TrimStart('@');
        public string PageComponent => Name + "Sayfasi";
        public string TitleTs => Ts.Str(Title);
        public string ReadPermissionTs => Ts.Str(ReadPermissionCode);
        public List<FieldView> RefFields => By.Where(f => f.RefEntity != null).ToList();
        public string LocalSeceneklerTs => string.Join(", ", RefFields.Where(f => f.IsLocalRef).Select(f => f.TsSecenekler).Distinct().Order(StringComparer.Ordinal));
        public List<TsImport> ExternalImports => RefFields.Where(f => f.IsExternalRef).GroupBy(f => f.RefModuleKebab!)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new TsImport(g.Key, string.Join(", ", g.Select(f => f.TsSecenekler).Distinct().Order(StringComparer.Ordinal)))).ToList();
    }

    public sealed record BaseColumnView(string Name, string Column, string ColumnType, bool Nullable);

    public sealed class PermissionView
    {
        public required string Code { get; init; }
        /// <summary>Modül adıyla: "stok.kart.okuma".</summary>
        public required string FullCode { get; init; }
        public required string ConstName { get; init; }
        public required string DisplayName { get; init; }
        /// <summary>XML belge yorumu için kaçışlı ad.</summary>
        public string Summary => EntityView.Xml(DisplayName)!;
        /// <summary>C# string literal içeriği için kaçışlı ad.</summary>
        public string Literal => EntityView.Cs(DisplayName);
    }

    public sealed class EventView
    {
        public required string Name { get; init; }
        public required string Aggregate { get; init; }
        public required string IdName { get; init; }
        public required string Command { get; init; }
        public string? Description { get; init; }
    }

    /// <summary>Repo köküne göre yollar (Projects/backend/{root}/...) — classic-usbs.</summary>
    public sealed class ModulePaths
    {
        public required string Domain { get; init; }
        public required string Dtos { get; init; }
        public required string Application { get; init; }
        public required string Data { get; init; }
        public required string Api { get; init; }
        public required string Solution { get; init; }
        public required string SolutionFolder { get; init; }

        /// <summary>Modül projelerinden repo köküne göreli yol (csproj referansları için).</summary>
        public string ToRepoRoot => @"..\..\..\..\..\..";

        public static ModulePaths For(string root, string module)
        {
            var backend = $"Projects/backend/{root}";
            var services = $"{backend}/{root}.Services/{module}";
            return new ModulePaths
            {
                Domain = $"{backend}/{root}.Common/{root}.Common.Domain",
                Dtos = $"{backend}/{root}.Common.Dtos",
                Application = $"{services}/{root}.{module}.Application",
                Data = $"{services}/{root}.{module}.Data",
                Api = $"{services}/{root}.{module}.API",
                Solution = $"{backend}/{root}.sln",
                SolutionFolder = $"Services/{module}"
            };
        }
    }

    public sealed class EntityView
    {
        public required string Name { get; init; }
        public required string Table { get; init; }
        public required string DbSetName { get; init; }
        public string? Description { get; init; }
        public required string PkName { get; init; }
        public required List<FieldView> Fields { get; init; }
        public required List<RelationView> Relations { get; init; }

        /// <summary>DTO'da adı farklı olan alanlar (Mapster eşlemesi gerektirir).</summary>
        public List<FieldView> DtoNamedFields => Fields.Where(f => !string.IsNullOrEmpty(f.DtoName)).ToList();
        public bool HasDtoNames => DtoNamedFields.Count > 0;

        // modular-rest
        public string Kind { get; init; } = EntityKinds.Tanim;
        public bool IsTanim => Kind == EntityKinds.Tanim;
        public bool IsBelge => Kind == EntityKinds.Belge;
        public bool IsDefter => Kind == EntityKinds.Defter;
        /// <summary>Güncelleme ve silme uçları var mı (defter append-only).</summary>
        public bool IsMutable => !IsDefter;
        public bool IsSoftDeletable => !IsDefter && !IsLine;
        public string Route { get; init; } = "";
        /// <summary>Hata kodu öneki: "stok.birim".</summary>
        public string ErrorPrefix { get; init; } = "";
        public string Var => Naming.ToCamelIdentifier(Name);
        public EntityView? Lines { get; init; }
        public bool HasLines => Lines != null;
        public bool IsLine => HeaderName != null;
        public string? HeaderName { get; init; }
        public string? HeaderFk => HeaderName == null ? null : HeaderName + "Id";
        public List<string> States { get; init; } = new();
        public bool HasStates => States.Count > 0;
        public string? InitialState => States.FirstOrDefault();
        public string StateEnum => Name + "Durumu";
        public List<CommandView> Commands { get; init; } = new();
        public List<UniqueView> Uniques { get; init; } = new();
        public string? ReadPermission { get; init; }
        public string? WritePermission { get; init; }
        public List<FieldView> LocalRefs => Fields.Where(f => f.IsLocalRef).ToList();
        public List<FieldView> ExternalRefs => Fields.Where(f => f.IsExternalRef).ToList();
        public bool HasExternalRefs => ExternalRefs.Count > 0;
        /// <summary>Başlıkta ya da satırlarda modüller arası referans var mı (servis ExternalReferences alır).</summary>
        public bool NeedsExternalReferences => HasExternalRefs || (Lines?.HasExternalRefs ?? false);
        public List<FieldView> SortableFields => Fields.Where(f => f.IsSortable).ToList();
        public List<FieldView> ValidatedFields => Fields.Where(f => f.ValidatorRules.Length > 0).ToList();

        /// <summary>"string kod, string ad" (constructor/Guncelle parametreleri).</summary>
        public string ParamList => string.Join(", ", Fields.Select(f => $"{f.EntityType} {f.ParamName}"));
        public string ArgList => string.Join(", ", Fields.Select(f => f.ParamName));

        /// <summary>"istek.Kod, istek.Ad" — istek DTO'sundan argüman listesi.</summary>
        public string ArgsIstek => ArgsFrom("istek");

        /// <summary>"s.StokKartiId, s.Miktar" — satır (lambda değişkeni s) argümanları.</summary>
        public string ArgsS => ArgsFrom("s");

        /// <summary>"x.Id, x.Kod, x.Ad" — DTO kurucu argümanları (Id dahil).</summary>
        public string DtoArgsX => string.Join(", ", new[] { "x.Id" }.Concat(Fields.Select(f => $"x.{f.Name}")));

        public bool HasCommands => Commands.Count > 0;

        public List<ProjectionView> Projections { get; init; } = new();
        public bool HasProjections => Projections.Count > 0;
        public string? NumberingSeries { get; init; }
        public bool HasNumbering => NumberingSeries != null;
        public int NumberingDigits { get; init; }
        /// <summary>Numara dönemi ifadesi: "istek.Tarih.Year", "DateTime.UtcNow.Year" ya da "null" (yıllık değil).</summary>
        public string NumberingYear { get; init; } = "null";
        public List<FieldView> DecimalFields => Fields.Where(f => f.IsDecimal).ToList();
        /// <summary>Ters kayıt kurucu argümanları: decimal alanlar eksi işaretli ("-kaynak.Miktar"), diğerleri aynen.</summary>
        public string ReversalArgs => string.Join(", ", Fields.Select(f => f.IsDecimal ? $"-kaynak.{f.Name}" : $"kaynak.{f.Name}"));
        /// <summary>DTO'ya eklenen üretici alanları (Numara, Durum, TersKaydiId) ile tam okuma modeli parametreleri.</summary>
        public string FullDtoParams => DtoParams
            + (HasNumbering ? ", string Numara" : "")
            + (HasStates ? $", {StateEnum} Durum" : "")
            + (IsDefter ? ", Guid? TersKaydiId" : "");
        public string FullDtoArgsX => DtoArgsX
            + (HasNumbering ? ", x.Numara" : "")
            + (HasStates ? ", x.Durum" : "")
            + (IsDefter ? ", x.TersKaydiId" : "");

        /// <summary>Liste ucunun DTO'su: satırlı belgede satırsız özet, diğerlerinde tam DTO.</summary>
        public string ListDto => HasLines ? Name + "ListeDto" : Name + "Dto";

        // --- Liste filtresi (Aşama 4b): ?ara=...&birimId=...&aktif=true&tarihBaslangic=... ---

        /// <summary>Filtre kaydı: <c>BirimFiltresi</c> (sorgu dizesinden bağlanır).</summary>
        public string FilterRecord => Name + "Filtresi";
        /// <summary>Metin araması yapılan alanlar (string; numaralı belgede Numara da).</summary>
        public List<FieldView> SearchFields => Fields.Where(f => f.IsString).ToList();
        public bool HasSearch => SearchFields.Count > 0 || HasNumbering;
        public List<FieldView> RefFilterFields => Fields.Where(f => f.RefEntity != null).ToList();
        public List<FieldView> BoolFilterFields => Fields.Where(f => f.Type == TypeMap.Bool).ToList();
        public List<FieldView> DateFilterFields => Fields.Where(f => f.Type is TypeMap.DateOnly or TypeMap.DateTime).ToList();
        /// <summary>"string? Ara = null, Guid? BirimId = null, bool? Aktif = null, DateOnly? TarihBaslangic = null, ..."</summary>
        public string FilterRecordParams => string.Join(", ", new[] { "string? Ara = null" }
            .Concat(RefFilterFields.Select(f => $"Guid? {f.Name} = null"))
            .Concat(BoolFilterFields.Select(f => $"bool? {f.Name} = null"))
            .Concat(DateFilterFields.SelectMany(f => new[] { $"{f.Type}? {f.Name}Baslangic = null", $"{f.Type}? {f.Name}Bitis = null" }))
            .Concat(HasStates ? [$"{StateEnum}? Durum = null"] : []));
        /// <summary>TS filtre tipinin satırları: "ara?: string | null;" ...</summary>
        public List<string> FilterTypeLinesTs => new[] { "ara?: string | null;" }
            .Concat(RefFilterFields.Select(f => $"{f.TsName}?: string | null;"))
            .Concat(BoolFilterFields.Select(f => $"{f.TsName}?: boolean | null;"))
            .Concat(DateFilterFields.SelectMany(f => new[] { $"{f.TsName}Baslangic?: string | null;", $"{f.TsName}Bitis?: string | null;" }))
            .Concat(HasStates ? [$"durum?: {StateEnum} | null;"] : [])
            .ToList();
        /// <summary>Ön yüz filtre alanları (AlanTanimi nesneleri).</summary>
        public List<string> FilterAlanlarTs => RefFilterFields.Select(f => f.AlanTsFiltre)
            .Concat(BoolFilterFields.Select(f => $"{{ ad: \"{f.TsName}\", etiket: {f.LabelTs}, tip: \"secim\", secimler: evetHayirSecimleri }}"))
            .Concat(DateFilterFields.SelectMany(f => new[]
            {
                $"{{ ad: \"{f.TsName}Baslangic\", etiket: {Ts.Str(f.Label + " (başlangıç)")}, tip: \"tarih\" }}",
                $"{{ ad: \"{f.TsName}Bitis\", etiket: {Ts.Str(f.Label + " (bitiş)")}, tip: \"tarih\" }}",
            }))
            .Concat(HasStates
                ? [$"{{ ad: \"durum\", etiket: {DurumLabelTs}, tip: \"secim\", secimler: [{string.Join(", ", States.Select(s => $"{{ label: {Ts.Str(StateLabels.GetValueOrDefault(s) ?? Naming.Humanize(s))}, value: \"{s}\" }}"))}] }}"]
                : [])
            .ToList();
        public bool HasBoolFilters => BoolFilterFields.Count > 0;

        /// <summary>Arama koşulu (ara: küçük harfli arama metni).</summary>
        /// <remarks>Küçük ve büyük harfe çevirerek iki kez bakılır: Türkçe kültürde "VIDA".ToLower() "vıda" olur, büyük harf eşleşmesi yakalar.</remarks>
        public string SearchPredicate => string.Join(" || ", SearchFields
            .Select(f => (Field: f.Name, f.Nullable))
            .Concat(HasNumbering ? [(Field: "Numara", Nullable: false)] : [])
            .Select(s => s.Nullable
                ? $"(x.{s.Field} != null && (x.{s.Field}.ToLower().Contains(ara) || x.{s.Field}.ToUpper().Contains(araBuyuk)))"
                : $"x.{s.Field}.ToLower().Contains(ara) || x.{s.Field}.ToUpper().Contains(araBuyuk)"));

        // --- react-prime (ön yüz) ---

        public string? ReadPermissionCode { get; init; }
        public string? WritePermissionCode { get; init; }
        /// <summary>Sayfa/menü başlığı (ui.title ya da addan).</summary>
        public string Title { get; init; } = "";
        /// <summary>Tek kayıt adı (ui.item ya da addan).</summary>
        public string Item { get; init; } = "";
        /// <summary>Lookup'ta görünen alan (ui.display, ad/unvan/başlık ya da ilk zorunlu metin).</summary>
        public string? DisplayField { get; init; }
        public List<string> ListFieldNames { get; init; } = new();
        public List<FieldView> ListFields => ListFieldNames.Select(n => Fields.First(f => f.Name == n)).ToList();
        public string NumaraLabel { get; init; } = "Numara";
        public string DurumLabel { get; init; } = "Durum";
        /// <summary>Durum etiketleri (ui.labels içinde durum adı verilenler).</summary>
        public Dictionary<string, string> StateLabels { get; init; } = new();
        public bool HasStateLabels => StateLabels.Count > 0;
        public string StateLabelsTs => "{ " + string.Join(", ", StateLabels.Select(kv => $"{kv.Key}: {Ts.Str(kv.Value)}")) + " }";
        /// <summary>TS API nesnesi: "birimler", "malzemeFisiler".</summary>
        public string TsResource => Naming.ToCamelIdentifier(DbSetName).TrimStart('@');
        public string TsVar => Naming.ToCamelIdentifier(Name).TrimStart('@');
        public string TitleTs => Ts.Str(Title);
        public string ItemTs => Ts.Str(Item);
        public string NumaraLabelTs => Ts.Str(NumaraLabel);
        public string DurumLabelTs => Ts.Str(DurumLabel);
        public string ReadPermissionTs => Ts.Str(ReadPermissionCode);
        public string WritePermissionTs => Ts.Str(WritePermissionCode);
        public string? DisplaySortKey => DisplayField?.ToLowerInvariant();
        public string ListFieldsTs => string.Join(", ", ListFields.Select(f => $"\"{f.TsName}\""));
        public string TsSecenekler => Naming.ToCamelIdentifier(Name).TrimStart('@') + "Secenekleri";
        public string TsGovde => Naming.ToCamelIdentifier(Name).TrimStart('@') + "Govdesi";
        public string PageComponent => Name + "Sayfasi";
        public string? DisplayTs => DisplayField == null ? null : System.Text.Json.JsonNamingPolicy.CamelCase.ConvertName(DisplayField);
        public string StatesTs => string.Join(" | ", States.Select(s => $"\"{s}\""));
        public string StatesArrayTs => string.Join(", ", States.Select(s => $"\"{s}\""));
        /// <summary>Referans alanları (satırlar ve projeksiyonlar dahil; lookup içe aktarımları için).</summary>
        public List<FieldView> AllRefFields => Fields.Concat(Lines?.Fields ?? new()).Where(f => f.RefEntity != null).ToList();
        /// <summary>Aynı modülün lookup fonksiyonları: "birimSecenekleri, stokKartiSecenekleri".</summary>
        public string LocalSeceneklerTs => string.Join(", ", AllRefFields.Where(f => f.IsLocalRef).Select(f => f.TsSecenekler).Distinct().Order(StringComparer.Ordinal));
        /// <summary>Başka modüllerin lookup'ları: modül kebab → fonksiyon adları.</summary>
        public List<TsImport> ExternalImports => AllRefFields.Where(f => f.IsExternalRef).GroupBy(f => f.RefModuleKebab!)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new TsImport(g.Key, string.Join(", ", g.Select(f => f.TsSecenekler).Distinct().Order(StringComparer.Ordinal)))).ToList();

        private string ArgsFrom(string source) => string.Join(", ", Fields.Select(f => $"{source}.{f.Name}"));

        /// <summary>"Guid Id, string Kod, string Ad" — DTO record parametreleri (Id dahil).</summary>
        public string DtoParams => string.Join(", ", new[] { "Guid Id" }.Concat(Fields.Select(f => $"{f.EntityType} {f.Name}")));

        /// <summary>"string Kod, string Ad" — kaydetme isteği record parametreleri.</summary>
        public string RequestParams => string.Join(", ", Fields.Select(f => $"{f.EntityType} {f.Name}"));

        public static EntityView From(CodeGenModel model, EntityModel e) =>
            From(model, e, Naming.ToKebab(model.Module), new Dictionary<string, string>());

        public static EntityView From(CodeGenModel model, EntityModel e, string moduleKebab, IReadOnlyDictionary<string, string> permissionConsts, string? header = null)
        {
            string? Const(string? code) => code != null && permissionConsts.TryGetValue(code, out var c) ? c : null;
            var fields = e.Fields.Select(f => FieldView.From(f, model)).ToList();
            foreach (var field in fields)
                field.Label = e.Ui?.Labels?.GetValueOrDefault(field.Name) ?? Naming.Humanize(field.Name, dropId: field.RefEntity != null);
            var write = Const(e.WritePermission);
            string? Full(string? code) => code == null ? null : $"{model.Module.ToLowerInvariant()}.{code}";

            return new EntityView
            {
                Name = e.Name,
                Table = e.Table!,
                DbSetName = e.DbSetName!,
                Description = Xml(e.Description),
                PkName = PostgresDdlGenerator.ConstraintName("pk", e.Table!),
                Fields = fields,
                Relations = e.Relations.Select(r => RelationView.From(e, r)).ToList(),
                Kind = e.Kind ?? EntityKinds.Tanim,
                Route = e.Route ?? Naming.ToKebab(e.DbSetName!),
                ErrorPrefix = $"{moduleKebab}.{Naming.ToKebab(e.Name)}",
                HeaderName = header,
                Lines = e.Lines == null ? null : From(model, e.Lines, moduleKebab, permissionConsts, header: e.Name),
                States = e.States ?? new(),
                Commands = (e.Commands ?? new()).Select(c => new CommandView
                {
                    Name = c.Name,
                    Route = Naming.ToKebab(c.Name),
                    From = c.From,
                    To = c.To,
                    StatePattern = string.Join(" or ", c.From.Select(s => $"{e.Name}Durumu.{s}")),
                    PermissionConst = Const(c.Permission) ?? write,
                    PermissionCode = Full(c.Permission ?? e.WritePermission),
                    Label = e.Ui?.Labels?.GetValueOrDefault(c.Name) ?? Naming.Humanize(c.Name),
                    Raises = c.Raises,
                    Description = Xml(c.Description)
                }).ToList(),
                Uniques = (e.Unique ?? new()).Select(u => UniqueView.From(u, fields, e.Name)).ToList(),
                ReadPermission = Const(e.ReadPermission),
                ReadPermissionCode = Full(e.ReadPermission),
                WritePermissionCode = Full(e.WritePermission),
                Title = e.Ui?.Title ?? Naming.Humanize(e.Name),
                Item = e.Ui?.Item ?? Naming.Humanize(e.Name),
                DisplayField = e.Ui?.Display ?? (e.Numbering != null ? "Numara" : null) ?? fields.FirstOrDefault(f => f.Name is "Ad" or "Adi" or "Unvan" or "Baslik")?.Name
                               ?? fields.FirstOrDefault(f => f.IsString && f.Nullable == false)?.Name,
                ListFieldNames = e.Ui?.List ?? fields.Where(f => f.Type is not TypeMap.Bytes && !(f.IsString && (f.MaxLength ?? 1000) > 200) && !(f.IsGuid && f.RefEntity == null))
                    .Take(6).Select(f => f.Name).ToList(),
                NumaraLabel = e.Ui?.Labels?.GetValueOrDefault("Numara") ?? "Numara",
                DurumLabel = e.Ui?.Labels?.GetValueOrDefault("Durum") ?? "Durum",
                StateLabels = (e.States ?? new()).Where(s => e.Ui?.Labels?.ContainsKey(s) == true).ToDictionary(s => s, s => e.Ui!.Labels![s]),
                WritePermission = write,
                NumberingSeries = e.Numbering?.Series,
                NumberingDigits = e.Numbering?.Digits ?? 6,
                NumberingYear = e.Numbering == null || e.Numbering.Yearly == false
                    ? "null"
                    : e.Numbering.DateField != null ? $"istek.{e.Numbering.DateField}.Year" : "DateTime.UtcNow.Year",
                Projections = (e.Projections ?? new()).Select(p => new ProjectionView
                {
                    Name = p.Name,
                    Table = p.Table!,
                    DbSetName = p.DbSetName!,
                    Route = p.Route ?? Naming.ToKebab(p.DbSetName!),
                    By = p.By.Select(n => fields.First(f => f.Name == n)).ToList(),
                    Sum = p.Sum.Select(n => fields.First(f => f.Name == n)).ToList(),
                    Title = p.Title ?? Naming.Humanize(p.Name),
                    ReadPermissionCode = Full(e.ReadPermission)
                }).ToList()
            };
        }

        internal static string? Xml(string? text) =>
            text?.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

        internal static string Cs(string text) => text.Replace("\\", "\\\\").Replace("\"", "\\\"");
    }

    /// <summary>TS içe aktarımı: <c>import { Names } from "@/moduller/{Module}/api.gen"</c>.</summary>
    public sealed record TsImport(string Module, string Names);

    /// <summary>TypeScript sabit yardımcıları.</summary>
    public static class Ts
    {
        /// <summary>JS dize sabiti: "Malzeme \"fişi\"".</summary>
        public static string Str(string? value) =>
            value == null ? "null" : "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\r", "") + "\"";
    }

    public sealed class CommandView
    {
        public required string Name { get; init; }
        public required string Route { get; init; }
        public required List<string> From { get; init; }
        public required string To { get; init; }
        /// <summary>"MalzemeFisiDurumu.Taslak or MalzemeFisiDurumu.Onayli"</summary>
        public required string StatePattern { get; init; }
        public string? PermissionConst { get; init; }
        public string? Raises { get; init; }
        public string? Description { get; init; }
        public string FromText => string.Join(", ", From);

        // react-prime
        public string? PermissionCode { get; init; }
        public string Label { get; init; } = "";
        public string FromTs => string.Join(", ", From.Select(s => $"\"{s}\""));
        public string TsName => Naming.ToCamelIdentifier(Name).TrimStart('@');
        public string LabelTs => Ts.Str(Label);
        public string PermissionTs => Ts.Str(PermissionCode);
    }

    public sealed class UniqueView
    {
        public required List<FieldView> Fields { get; init; }
        /// <summary>"x => x.Kod" ya da "x => new { x.DepoId, x.Kod }"</summary>
        public required string IndexExpression { get; init; }
        /// <summary>"x.DepoId == istek.DepoId &amp;&amp; x.Kod == istek.Kod"</summary>
        public required string Predicate { get; init; }
        public required string ErrorCode { get; init; }
        public required string Message { get; init; }

        public static UniqueView From(string unique, List<FieldView> all, string entity)
        {
            var fields = unique.Split('+').Select(n => all.First(f => f.Name == n)).ToList();
            return new UniqueView
            {
                Fields = fields,
                IndexExpression = fields.Count == 1 ? $"x => x.{fields[0].Name}" : $"x => new {{ {string.Join(", ", fields.Select(f => "x." + f.Name))} }}",
                Predicate = string.Join(" && ", fields.Select(f => $"x.{f.Name} == istek.{f.Name}")),
                ErrorCode = string.Join("-", fields.Select(f => Naming.ToKebab(f.Name))) + "-tekrar",
                Message = fields.Count == 1
                    ? $"Bu {fields[0].Name} değerine sahip başka bir {entity} kaydı var."
                    : $"Bu {string.Join(" + ", fields.Select(f => f.Name))} birleşimine sahip başka bir {entity} kaydı var."
            };
        }
    }

    public sealed class FieldView
    {
        public required string Name { get; init; }
        public required string Column { get; init; }
        public required string ColumnType { get; init; }
        public required bool Nullable { get; init; }
        /// <summary>Entity'deki C# tipi (nullable işaretiyle).</summary>
        public required string EntityType { get; init; }
        /// <summary>DTO'daki C# tipi (enum'lar int olarak taşınır).</summary>
        public required string DtoType { get; init; }
        /// <summary>Nullable olmayan string için " = string.Empty;" gibi başlangıç değeri, yoksa boş.</summary>
        public required string Initializer { get; init; }
        public required bool IsString { get; init; }
        public required bool IsGuid { get; init; }
        public required bool IsDecimal { get; init; }
        public int? MaxLength { get; init; }
        public int? Precision { get; init; }
        public int? Scale { get; init; }
        public string? DtoName { get; init; }
        /// <summary>DTO'daki property adı: dtoName verilmişse o, yoksa Name.</summary>
        public string DtoPropertyName => string.IsNullOrEmpty(DtoName) ? Name : DtoName;
        public string? Description { get; init; }

        // react-prime (ön yüz)

        /// <summary>Kanonik model tipi (string, int, decimal, Guid, DateOnly ...).</summary>
        public string Type { get; init; } = "";
        public string Label { get; set; } = "";
        /// <summary>JSON adı (System.Text.Json camelCase; modular-rest DTO'ları alan adını kullanır): "kdvOrani".</summary>
        public string TsName => System.Text.Json.JsonNamingPolicy.CamelCase.ConvertName(Name);
        public string TsBaseType => Type switch
        {
            TypeMap.String or TypeMap.Guid or TypeMap.DateOnly or TypeMap.DateTime or TypeMap.Bytes => "string",
            TypeMap.Bool => "boolean",
            _ => "number"
        };
        public string TsType => TsBaseType + (Nullable ? " | null" : "");
        /// <summary>Formdaki kısmi kayıttan kaydetme gövdesine: " ?? null", " ?? false" ya da " as number".</summary>
        public string GovdeSuffix => Nullable ? " ?? null" : Type == TypeMap.Bool ? " ?? false" : $" as {TsBaseType}";
        /// <summary>Liste/form alan tanımı (AlanTanimi) nesnesi.</summary>
        public string AlanTs => Alan(sort: true, required: true);
        /// <summary>Satır alanı: sıralama yok.</summary>
        public string AlanTsSatir => Alan(sort: false, required: true);
        /// <summary>Filtre alanı: zorunlu değil, sıralama yok.</summary>
        public string AlanTsFiltre => Alan(sort: false, required: false);

        private string Alan(bool sort, bool required)
        {
            var parts = new List<string> { $"ad: \"{TsName}\"", $"etiket: {LabelTs}", $"tip: \"{TsKind}\"" };
            if (required && !Nullable && TsKind != "onay") parts.Add("zorunlu: true");
            if (MaxLength.HasValue) parts.Add($"azami: {MaxLength}");
            if (TsKind == "sayi") parts.Add($"ondalik: {Decimals}");
            if (sort && IsSortable) parts.Add($"siralama: \"{SortKey}\"");
            if (TsSecenekler != null) parts.Add($"secenekler: {TsSecenekler}");
            return "{ " + string.Join(", ", parts) + " }";
        }
        /// <summary>Çalışma zamanındaki alan tipi (src/ozfw/alanlar): metin, uzunMetin, sayi, onay, tarih, tarihSaat, referans, guid, ikili.</summary>
        public string TsKind => Type switch
        {
            _ when RefEntity != null => "referans",
            TypeMap.String => (MaxLength ?? 1000) > 200 ? "uzunMetin" : "metin",
            TypeMap.Bool => "onay",
            TypeMap.DateOnly => "tarih",
            TypeMap.DateTime => "tarihSaat",
            TypeMap.Guid => "guid",
            TypeMap.Bytes => "ikili",
            _ => "sayi"
        };
        /// <summary>Sayı alanında ondalık hane: tam sayılarda 0, decimal'de scale (yoksa 2).</summary>
        public int Decimals => Type switch
        {
            TypeMap.Decimal => Scale ?? 2,
            TypeMap.Double => 4,
            _ => 0
        };
        public string LabelTs => Ts.Str(Label);
        /// <summary>Lookup fonksiyonu: "birimSecenekleri".</summary>
        public string? TsSecenekler => RefEntity == null ? null : Naming.ToCamelIdentifier(RefEntity).TrimStart('@') + "Secenekleri";
        public string? RefModuleKebab => RefModule == null ? null : Naming.ToKebab(RefModule);

        // modular-rest
        public string ParamName => Naming.ToCamelIdentifier(Name);
        public string Kebab => Naming.ToKebab(Name);
        public bool IsLocalRef { get; init; }
        public bool IsExternalRef { get; init; }
        public string? RefModule { get; init; }
        public string? RefEntity { get; init; }
        /// <summary>Yerel referansın hedef DbSet'i (varlık kontrolü için).</summary>
        public string? RefDbSet { get; init; }
        public bool IsSortable { get; init; }
        /// <summary>Sıralama anahtarı: alan adının küçük harfi ("stokkartiid").</summary>
        public string SortKey => Name.ToLowerInvariant();
        /// <summary>FluentValidation zinciri: ".NotEmpty().MaximumLength(20)" — yoksa boş.</summary>
        public required string ValidatorRules { get; init; }

        public static FieldView From(FieldModel f) => From(f, null);

        public static FieldView From(FieldModel f, CodeGenModel? model)
        {
            var isEnum = TypeMap.IsEnum(f.Type);
            var clr = isEnum ? f.Type[TypeMap.EnumPrefix.Length..] : f.Type;
            var dtoClr = isEnum ? "int" : clr;
            var isRef = f.Type is TypeMap.String or TypeMap.Bytes;
            string Suffix(string t) => f.Nullable ? t + "?" : t;

            var external = f.Ref != null && f.Ref.Contains('.');
            var refParts = f.Ref?.Split('.');
            var target = model?.Entities.FirstOrDefault(x => !external && x.Name == f.Ref);

            var rules = new List<string>();
            if (!f.Nullable && f.Type is TypeMap.String or TypeMap.Guid or TypeMap.DateOnly or TypeMap.DateTime)
                rules.Add("NotEmpty()");
            if (f.MaxLength.HasValue)
                rules.Add($"MaximumLength({f.MaxLength})");
            if (f.Precision.HasValue)
                rules.Add($"PrecisionScale({f.Precision}, {f.Scale ?? 0}, true)");

            return new FieldView
            {
                Name = f.Name,
                Column = f.Column!,
                ColumnType = TypeMap.ToPostgres(f),
                Nullable = f.Nullable,
                EntityType = Suffix(clr),
                DtoType = Suffix(dtoClr),
                Initializer = !f.Nullable && isRef ? (f.Type == TypeMap.String ? " = string.Empty;" : " = Array.Empty<byte>();") : "",
                IsString = f.Type == TypeMap.String,
                IsGuid = f.Type == TypeMap.Guid,
                IsDecimal = f.Type == TypeMap.Decimal,
                MaxLength = f.MaxLength,
                Precision = f.Precision,
                Scale = f.Scale,
                DtoName = f.DtoName,
                Description = EntityView.Xml(f.Description),
                IsLocalRef = f.Ref != null && !external,
                IsExternalRef = external,
                RefModule = external ? refParts![0] : null,
                RefEntity = f.Ref == null ? null : refParts![^1],
                RefDbSet = target?.DbSetName,
                IsSortable = f.Type is not (TypeMap.Bytes or TypeMap.Geometry),
                Type = f.Type,
                ValidatorRules = rules.Count == 0 ? "" : "." + string.Join(".", rules)
            };
        }
    }

    public sealed class RelationView
    {
        public required string Name { get; init; }
        public required string Target { get; init; }
        public required string FkField { get; init; }
        public required bool Required { get; init; }
        public required string DeleteBehavior { get; init; }
        public required string ConstraintName { get; init; }
        public required string IndexName { get; init; }

        public static RelationView From(EntityModel e, RelationModel r)
        {
            var column = e.Fields.First(f => f.Name == r.FkField).Column!;
            return new RelationView
            {
                Name = r.Name!,
                Target = r.Target,
                FkField = r.FkField!,
                Required = r.Required == true,
                DeleteBehavior = r.OnDelete switch
                {
                    OnDeleteActions.Cascade => "Cascade",
                    OnDeleteActions.SetNull => "SetNull",
                    OnDeleteActions.NoAction => "NoAction",
                    _ => "Restrict"
                },
                ConstraintName = PostgresDdlGenerator.ConstraintName("fk", e.Table!, column),
                IndexName = PostgresDdlGenerator.ConstraintName("ix", e.Table!, column)
            };
        }
    }
}
