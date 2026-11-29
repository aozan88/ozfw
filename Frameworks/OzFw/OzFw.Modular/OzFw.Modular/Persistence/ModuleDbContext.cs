using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using OzFw.Modular.Outbox;

namespace OzFw.Modular.Persistence;

/// <summary>
/// Modül DbContext'lerinin tabanı: modül şeması, outbox/inbox tabloları, soft-delete filtresi.
/// Aynı zamanda modülün iş birimidir. Bir modül yalnızca kendi DbContext'ine erişir.
/// </summary>
public abstract class ModuleDbContext(DbContextOptions options) : DbContext(options), IUnitOfWork
{
    public abstract string Schema { get; }

    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    public DbSet<OutboxConsumer> OutboxConsumers => Set<OutboxConsumer>();

    public DbSet<InboxMessage> InboxMessages => Set<InboxMessage>();

    public DbSet<NumberSeries> NumberSeries => Set<NumberSeries>();

    /// <summary>PostgreSQL'de iyimser kilit için kullanılan gölge özellik (xmin sistem kolonu).</summary>
    public const string ConcurrencyTokenProperty = "xmin";

    private const string NpgsqlProvider = "Npgsql.EntityFrameworkCore.PostgreSQL";

    /// <summary>Olayı, çağıranın SaveChanges'i ile aynı transaction'da outbox'a yazar.</summary>
    public void AddIntegrationEvent(IIntegrationEvent integrationEvent) =>
        OutboxMessages.Add(OutboxMessage.From(integrationEvent));

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfiguration(new OutboxMessageConfiguration());
        modelBuilder.ApplyConfiguration(new OutboxConsumerConfiguration());
        modelBuilder.ApplyConfiguration(new InboxMessageConfiguration());
        modelBuilder.ApplyConfiguration(new NumberSeriesConfiguration());

        ConfigureModule(modelBuilder);

        // İyimser kilit: PostgreSQL'de her satırın xmin'i eşzamanlılık belirteci olur (kolon oluşturulmaz, sistem kolonudur).
        // Aynı kaydı aynı anda değiştiren iki işlemden ikincisi DbUpdateConcurrencyException (HTTP 409) alır.
        var npgsql = Database.ProviderName == NpgsqlProvider;

        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            // Kimlikler domain'de (Guid v7) üretilir. EF "üretilen anahtar" sanırsa, yüklenmiş bir aggregate'e eklenen
            // yeni alt satırı var olan kayıt sayıp UPDATE dener (0 satır → eşzamanlılık hatası). Bu yüzden üretilmez işaretlenir.
            foreach (var key in entityType.FindPrimaryKey()?.Properties ?? [])
            {
                if (key.ClrType == typeof(Guid) && !key.IsShadowProperty())
                {
                    key.ValueGenerated = ValueGenerated.Never;
                }
            }

            if (npgsql && entityType.BaseType is null && !entityType.IsOwned()
                && (typeof(Entity).IsAssignableFrom(entityType.ClrType) || entityType.ClrType == typeof(NumberSeries)))
            {
                modelBuilder.Entity(entityType.ClrType).Property<uint>(ConcurrencyTokenProperty)
                    .HasColumnName("xmin").HasColumnType("xid").IsRowVersion();
            }

            if (entityType.BaseType is null && typeof(ISoftDeletable).IsAssignableFrom(entityType.ClrType))
            {
                var parameter = Expression.Parameter(entityType.ClrType, "e");
                var filter = Expression.Lambda(
                    Expression.Not(Expression.Property(parameter, nameof(ISoftDeletable.IsDeleted))), parameter);
                modelBuilder.Entity(entityType.ClrType).HasQueryFilter(filter);
            }
        }
    }

    /// <summary>Modülün kendi varlık konfigürasyonları.</summary>
    protected abstract void ConfigureModule(ModelBuilder modelBuilder);
}
