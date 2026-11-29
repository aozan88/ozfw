using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using OzFw.Modular.Security;

namespace OzFw.Modular.Persistence;

/// <summary>
/// Oluşturan/güncelleyen ve zaman alanlarını doldurur. <see cref="ICurrentUser"/> kayıtlı değilse (arka plan işi,
/// test) kullanıcı boş kalır.
/// </summary>
public sealed class AuditInterceptor(IServiceProvider services, TimeProvider timeProvider) : SaveChangesInterceptor
{
    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Apply(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Apply(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    private void Apply(DbContext? context)
    {
        if (context is null)
        {
            return;
        }

        var now = timeProvider.GetUtcNow();
        var userId = services.GetService<ICurrentUser>()?.UserId;

        foreach (var entry in context.ChangeTracker.Entries<AuditableAggregateRoot>())
        {
            if (entry.State == EntityState.Added)
            {
                AuditAccessor.SetCreated(entry.Entity, now, userId);
            }
            else if (entry.State == EntityState.Modified)
            {
                AuditAccessor.SetUpdated(entry.Entity, now, userId);
            }
        }
    }
}
