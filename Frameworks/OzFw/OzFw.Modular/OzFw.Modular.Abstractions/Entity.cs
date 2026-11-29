namespace OzFw.Modular;

/// <summary>Kimliği olan tüm domain varlıklarının tabanı. Kimlikler zaman sıralı Guid v7'dir.</summary>
public abstract class Entity
{
    public Guid Id { get; protected init; } = Guid.CreateVersion7();

    public override bool Equals(object? obj) =>
        obj is Entity other && other.GetType() == GetType() && other.Id == Id;

    public override int GetHashCode() => HashCode.Combine(GetType(), Id);
}

/// <summary>Kendi tutarlılık sınırı olan kök varlık. Domain olaylarını toplar.</summary>
public abstract class AggregateRoot : Entity
{
    private readonly List<IDomainEvent> _domainEvents = [];

    public IReadOnlyCollection<IDomainEvent> DomainEvents => _domainEvents.AsReadOnly();

    protected void Raise(IDomainEvent domainEvent) => _domainEvents.Add(domainEvent);

    public void ClearDomainEvents() => _domainEvents.Clear();
}

/// <summary>Modül içinde kalan olay. Modül dışına çıkacaksa entegrasyon olayına çevrilir.</summary>
public interface IDomainEvent;

/// <summary>Oluşturan/güncelleyen bilgisi altyapı (AuditInterceptor) tarafından doldurulur.</summary>
public interface IAuditable
{
    DateTimeOffset CreatedAt { get; }
    Guid? CreatedBy { get; }
    DateTimeOffset? UpdatedAt { get; }
    Guid? UpdatedBy { get; }
}

/// <summary>Silinmeyen, işaretlenen kayıtlar. ModuleDbContext bunlara otomatik sorgu filtresi koyar.</summary>
public interface ISoftDeletable
{
    bool IsDeleted { get; }
    void MarkDeleted();
}

/// <summary>Denetim alanlarını taşıyan kök varlık tabanı.</summary>
public abstract class AuditableAggregateRoot : AggregateRoot, IAuditable
{
    public DateTimeOffset CreatedAt { get; private set; }
    public Guid? CreatedBy { get; private set; }
    public DateTimeOffset? UpdatedAt { get; private set; }
    public Guid? UpdatedBy { get; private set; }

    internal void SetCreated(DateTimeOffset at, Guid? by) { CreatedAt = at; CreatedBy = by; }
    internal void SetUpdated(DateTimeOffset at, Guid? by) { UpdatedAt = at; UpdatedBy = by; }
}

/// <summary>Altyapının denetim alanlarını yazabilmesi için dar erişim noktası.</summary>
public static class AuditAccessor
{
    public static void SetCreated(AuditableAggregateRoot entity, DateTimeOffset at, Guid? by) => entity.SetCreated(at, by);
    public static void SetUpdated(AuditableAggregateRoot entity, DateTimeOffset at, Guid? by) => entity.SetUpdated(at, by);
}
