namespace OzFw.ScribanCodeGen.Model
{
    /// <summary>
    /// Paketin modelden beklediği kurallar (pack.yaml → rules). Aynı model farklı paketlerde farklı kısıtlara tabidir:
    /// classic-usbs yalnızca tanım tablolarını ve BaseEntity alanlarını bilir; modular-rest belge/defter ve modüller arası
    /// referans destekler.
    /// </summary>
    public sealed record ModelRules
    {
        public string PackName { get; init; } = "classic-usbs";

        /// <summary>Desteklenen aggregate türleri.</summary>
        public IReadOnlyList<string> Kinds { get; init; } = new[] { EntityKinds.Tanim };

        /// <summary>Tabandan gelen, modelde tanımlanamayan alanlar (PascalCase; snake_case kolon adıyla da karşılaştırılır).</summary>
        public IReadOnlyList<string> ReservedFields { get; init; } = BaseEntityFields.All.Select(b => b.Name).ToList();

        /// <summary>Ayrılmış alanların geldiği taban sınıf (hata mesajları için).</summary>
        public string BaseType { get; init; } = "BaseEntity";

        /// <summary>Başka modüldeki varlığa <c>ref</c> verilebilir mi.</summary>
        public bool CrossModuleRefs { get; init; }

        /// <summary>DbSet adı çoğullama kuralı: "s" (Name + "s") ya da "tr" (ünlü uyumuyla -ler/-lar).</summary>
        public string Plural { get; init; } = "s";

        public static ModelRules Classic { get; } = new();

        public string Pluralize(string name) => Plural == "tr" ? Naming.TurkishPlural(name) : name + "s";

        public bool IsReserved(string name) =>
            ReservedFields.Any(r => string.Equals(r, name, StringComparison.OrdinalIgnoreCase) ||
                                    string.Equals(Naming.ToSnake(r), name, StringComparison.OrdinalIgnoreCase));
    }
}
