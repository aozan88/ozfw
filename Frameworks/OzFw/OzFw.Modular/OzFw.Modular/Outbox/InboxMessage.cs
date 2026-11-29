using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OzFw.Modular.Persistence;

namespace OzFw.Modular.Outbox;

/// <summary>
/// Tüketici modülde işlenmiş olay kaydı. İşleyici kendi değişiklikleriyle aynı SaveChanges'te yazar; böylece olay
/// yeniden teslim edilse (outbox yeniden denemesi ya da broker) bile etki bir kez uygulanır.
/// </summary>
public sealed class InboxMessage
{
    public Guid EventId { get; init; }
    public string Handler { get; init; } = string.Empty;
    public DateTimeOffset ProcessedAt { get; init; }
}

internal sealed class InboxMessageConfiguration : IEntityTypeConfiguration<InboxMessage>
{
    public void Configure(EntityTypeBuilder<InboxMessage> builder)
    {
        builder.ToTable("inbox_messages");
        builder.HasKey(m => new { m.EventId, m.Handler });
        builder.Property(m => m.Handler).HasMaxLength(200);
    }
}

public static class InboxExtensions
{
    /// <summary>
    /// Olay bu işleyicide daha önce işlendiyse false döner. İşlenmediyse inbox kaydını ekler (çağıranın SaveChanges'i
    /// ile kalıcı olur) ve true döner:
    /// <code>if (!await db.TryBeginInboxAsync(e, nameof(StokRezervasyonu), ct)) return;</code>
    /// </summary>
    public static async Task<bool> TryBeginInboxAsync(this ModuleDbContext db, IIntegrationEvent e, string handler, CancellationToken ct)
    {
        if (db.InboxMessages.Local.Any(m => m.EventId == e.EventId && m.Handler == handler)
            || await db.InboxMessages.AnyAsync(m => m.EventId == e.EventId && m.Handler == handler, ct))
        {
            return false;
        }

        db.InboxMessages.Add(new InboxMessage { EventId = e.EventId, Handler = handler, ProcessedAt = DateTimeOffset.UtcNow });
        return true;
    }
}
