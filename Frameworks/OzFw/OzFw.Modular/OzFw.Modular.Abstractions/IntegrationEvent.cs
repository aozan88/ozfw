namespace OzFw.Modular;

/// <summary>
/// Modüller arası olay. Yayıncı modülün Contracts projesinde tanımlanır, outbox üzerinden en az bir kez teslim edilir.
/// Tüketiciler idempotent olmalıdır (bkz. inbox).
/// </summary>
public interface IIntegrationEvent
{
    Guid EventId { get; }
    DateTimeOffset OccurredAt { get; }
}

public abstract record IntegrationEvent : IIntegrationEvent
{
    public Guid EventId { get; init; } = Guid.CreateVersion7();
    public DateTimeOffset OccurredAt { get; init; } = DateTimeOffset.UtcNow;
}

public interface IIntegrationEventHandler<in TEvent> where TEvent : IIntegrationEvent
{
    Task HandleAsync(TEvent integrationEvent, CancellationToken cancellationToken);
}
