using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace OzFw.Modular.Persistence;

/// <summary>
/// Belge numara serisi sayacı (modül şemasında <c>number_series</c>). Seri + dönem (yıl; yıllık değilse 0) başına bir satır.
/// Sayaç belgeyle aynı kayıt işleminde artar: belge kaydedilmezse numara da harcanmaz. PostgreSQL'de satır xmin ile korunur;
/// eşzamanlı iki kayıttan biri <see cref="DbUpdateConcurrencyException"/> (409) alır.
/// </summary>
public sealed class NumberSeries
{
    private NumberSeries()
    {
    }

    internal NumberSeries(string series, int period)
    {
        Series = series;
        Period = period;
    }

    public Guid Id { get; private set; } = Guid.CreateVersion7();

    public string Series { get; private set; } = string.Empty;

    public int Period { get; private set; }

    public long Last { get; private set; }

    internal long Next() => ++Last;
}

internal sealed class NumberSeriesConfiguration : IEntityTypeConfiguration<NumberSeries>
{
    public void Configure(EntityTypeBuilder<NumberSeries> builder)
    {
        builder.ToTable("number_series");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Series).HasMaxLength(50).IsRequired();
        builder.HasIndex(x => new { x.Series, x.Period }).IsUnique();
    }
}

public static class NumberSeriesExtensions
{
    /// <summary>
    /// Serinin sonraki numarası: yıllık seride "MF2026000001", yıllık değilse "MF000001". Aynı iş birimi içinde birden çok
    /// çağrı sırayla artar (izlenen satır kullanılır).
    /// </summary>
    public static async Task<string> NextNumberAsync(this ModuleDbContext db, string series, int? year, int digits, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(series);
        var period = year ?? 0;
        var row = db.NumberSeries.Local.FirstOrDefault(s => s.Series == series && s.Period == period)
            ?? await db.NumberSeries.FirstOrDefaultAsync(s => s.Series == series && s.Period == period, ct);
        if (row is null)
        {
            row = new NumberSeries(series, period);
            db.NumberSeries.Add(row);
        }

        var value = row.Next().ToString().PadLeft(digits, '0');
        return year is null ? series + value : $"{series}{period}{value}";
    }
}
