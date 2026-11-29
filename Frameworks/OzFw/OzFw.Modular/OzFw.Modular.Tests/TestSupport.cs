using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OzFw.Modular.Modules;
using OzFw.Modular.Persistence;

namespace OzFw.Modular.Tests;

/// <summary>Elle ilerletilen saat.</summary>
internal sealed class ManualTimeProvider(DateTimeOffset start) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = start;

    public override DateTimeOffset GetUtcNow() => Now;

    public void Advance(TimeSpan by) => Now += by;
}

/// <summary>Kayıt doğrulaması için sahte modül; her modüle ayrı assembly verilir.</summary>
internal sealed class FakeModule(string name, Assembly assembly, string? schema = null, params string[] dependsOn) : IOzFwModule
{
    public string Name => name;
    public string Schema => schema ?? name.ToLowerInvariant();
    public IReadOnlyList<string> DependsOn => dependsOn;
    public Assembly Assembly => assembly;

    public void Register(IServiceCollection services, IConfiguration configuration)
    {
    }

    /// <summary>Sahte modüllere verilecek, birbirinden farklı assembly'ler.</summary>
    public static readonly Assembly[] Assemblies =
    [
        typeof(object).Assembly,
        typeof(Enumerable).Assembly,
        typeof(Uri).Assembly,
        typeof(System.Text.Json.JsonSerializer).Assembly,
        typeof(Microsoft.Extensions.Logging.ILogger).Assembly,
        typeof(IServiceCollection).Assembly,
    ];
}

public sealed class Urun : AuditableAggregateRoot, ISoftDeletable
{
    private Urun()
    {
    }

    public Urun(string kod) => Kod = kod;

    public string Kod { get; private set; } = string.Empty;
    public bool IsDeleted { get; private set; }

    public void Rename(string kod) => Kod = kod;

    public void MarkDeleted() => IsDeleted = true;
}

public sealed record UrunOlusturuldu(Guid UrunId, string Kod) : IntegrationEvent;

internal sealed class TestDbContext(DbContextOptions<TestDbContext> options) : ModuleDbContext(options)
{
    public override string Schema => "deneme";

    public DbSet<Urun> Urunler => Set<Urun>();

    protected override void ConfigureModule(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<Urun>(b =>
        {
            b.ToTable("urunler");
            b.Property(x => x.Kod).HasMaxLength(30);
        });
}
