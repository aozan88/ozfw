using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace OzFw.Modular.Outbox;

/// <summary>Yayınlanmayı bekleyen entegrasyon olayı. Yayıncı modülün şemasında, iş verisiyle aynı transaction'da yazılır.</summary>
public sealed class OutboxMessage
{
    internal static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private OutboxMessage()
    {
    }

    public Guid Id { get; private set; }
    public string Type { get; private set; } = string.Empty;
    public string Payload { get; private set; } = string.Empty;
    public DateTimeOffset OccurredAt { get; private set; }
    public DateTimeOffset? ProcessedAt { get; private set; }
    public DateTimeOffset? NextAttemptAt { get; private set; }
    public int AttemptCount { get; private set; }
    public string? Error { get; private set; }

    public static OutboxMessage From(IIntegrationEvent integrationEvent)
    {
        var type = integrationEvent.GetType();
        return new OutboxMessage
        {
            Id = integrationEvent.EventId,
            Type = $"{type.FullName}, {type.Assembly.GetName().Name}",
            Payload = JsonSerializer.Serialize(integrationEvent, type, JsonOptions),
            OccurredAt = integrationEvent.OccurredAt,
        };
    }

    internal void MarkProcessed(DateTimeOffset now)
    {
        ProcessedAt = now;
        Error = null;
    }

    /// <summary>Üstel geri çekilme: 2, 4, 8 ... en çok 1024 sn sonra yeniden dener.</summary>
    internal void MarkFailed(DateTimeOffset now, string error)
    {
        AttemptCount++;
        Error = error.Length > 4000 ? error[..4000] : error;
        NextAttemptAt = now.AddSeconds(Math.Pow(2, Math.Min(AttemptCount, 10)));
    }
}

/// <summary>Bir mesajı hangi süreç içi işleyicinin işlediği (yeniden denemede tekrar çalışmasın diye).</summary>
public sealed class OutboxConsumer
{
    public Guid MessageId { get; init; }
    public string Consumer { get; init; } = string.Empty;
    public DateTimeOffset ProcessedAt { get; init; }
}

internal sealed class OutboxMessageConfiguration : IEntityTypeConfiguration<OutboxMessage>
{
    public void Configure(EntityTypeBuilder<OutboxMessage> builder)
    {
        builder.ToTable("outbox_messages");
        builder.HasKey(m => m.Id);
        builder.Property(m => m.Type).HasMaxLength(500);
        builder.Property(m => m.Payload).HasColumnType("jsonb");
        builder.HasIndex(m => m.OccurredAt).HasFilter("processed_at IS NULL");
    }
}

internal sealed class OutboxConsumerConfiguration : IEntityTypeConfiguration<OutboxConsumer>
{
    public void Configure(EntityTypeBuilder<OutboxConsumer> builder)
    {
        builder.ToTable("outbox_consumers");
        builder.HasKey(c => new { c.MessageId, c.Consumer });
        builder.Property(c => c.Consumer).HasMaxLength(500);
    }
}
