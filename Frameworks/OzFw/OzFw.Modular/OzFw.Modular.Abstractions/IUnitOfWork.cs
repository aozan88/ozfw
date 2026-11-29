namespace OzFw.Modular;

/// <summary>
/// Bir komutun tüm değişikliklerini (varlıklar + outbox olayları) tek transaction'da kaydeder.
/// Repository'ler kaydetmez; komut sonunda bir kez <see cref="SaveChangesAsync"/> çağrılır.
/// </summary>
public interface IUnitOfWork
{
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);

    /// <summary>Olayı, aynı <see cref="SaveChangesAsync"/> ile kalıcı olacak şekilde outbox'a ekler.</summary>
    void AddIntegrationEvent(IIntegrationEvent integrationEvent);
}
