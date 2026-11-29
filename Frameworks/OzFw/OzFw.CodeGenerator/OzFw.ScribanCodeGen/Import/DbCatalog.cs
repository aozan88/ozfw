namespace OzFw.ScribanCodeGen.Import
{
    /// <summary>
    /// Veritabanı kataloğunun sağlayıcıdan bağımsız anlık görüntüsü (tablo, kolon, PK, FK, tekil anahtar, açıklama).
    /// <see cref="PostgresCatalogReader"/> doldurur; <see cref="DbModelImporter"/> taslak modele çevirir.
    /// </summary>
    public sealed record DbCatalog(IReadOnlyList<DbTable> Tables);

    public sealed record DbTable(
        string Schema,
        string Name,
        IReadOnlyList<DbColumn> Columns,
        IReadOnlyList<string> PrimaryKey,
        IReadOnlyList<DbForeignKey> ForeignKeys,
        IReadOnlyList<DbUniqueKey> UniqueKeys,
        string? Comment = null)
    {
        public DbColumn? Column(string name) => Columns.FirstOrDefault(c => c.Name == name);

        public override string ToString() => $"{Schema}.{Name}";
    }

    /// <param name="DataType">PostgreSQL <c>format_type</c> çıktısı: "character varying(100)", "numeric(18,4)", "uuid" ...</param>
    /// <param name="IsEnum">PostgreSQL enum tipi (CREATE TYPE ... AS ENUM).</param>
    public sealed record DbColumn(
        string Name,
        string DataType,
        bool Nullable,
        string? Default = null,
        bool Identity = false,
        bool Generated = false,
        string? Comment = null,
        bool IsEnum = false);

    /// <param name="OnDelete">restrict, cascade, setnull, noaction ya da setdefault.</param>
    public sealed record DbForeignKey(
        string Name,
        IReadOnlyList<string> Columns,
        string RefSchema,
        string RefTable,
        IReadOnlyList<string> RefColumns,
        string OnDelete = "noaction");

    /// <param name="Predicate">Kısmi index koşulu, ör. "(is_deleted = false)".</param>
    /// <param name="HasExpression">Index bir ifade içeriyor (lower(kod) gibi); kolonlar eksik olabilir.</param>
    public sealed record DbUniqueKey(
        string Name,
        IReadOnlyList<string> Columns,
        string? Predicate = null,
        bool HasExpression = false);
}
