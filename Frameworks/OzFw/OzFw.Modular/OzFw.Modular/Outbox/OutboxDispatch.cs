using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OzFw.Modular.Persistence;

namespace OzFw.Modular.Outbox;

public sealed class OutboxOptions
{
    public const string Section = "Outbox";

    public bool Enabled { get; set; } = true;
    public int PollingIntervalMs { get; set; } = 1000;
    public int BatchSize { get; set; } = 50;

    /// <summary>Bu kadar başarısız denemeden sonra mesaj bırakılır (Error alanında son hata kalır).</summary>
    public int MaxAttempts { get; set; } = 10;
}

/// <summary>Dağıtıcıya verilen bağlam: mesajın okunduğu modül DbContext'i, mesaj ve çözülmüş olay.</summary>
public sealed record OutboxDispatchContext(ModuleDbContext Db, OutboxMessage Message, IIntegrationEvent Event);

/// <summary>
/// Outbox'tan okunan olayı iletir. Topoloji burada seçilir: tek süreçte <see cref="InProcessOutboxDispatcher"/>,
/// ayrı servislerde bir broker dağıtıcısı (RabbitMQ/Kafka). Hata fırlatırsa mesaj geri çekilmeyle yeniden denenir.
/// </summary>
public interface IOutboxDispatcher
{
    Task DispatchAsync(OutboxDispatchContext context, CancellationToken cancellationToken);
}

/// <summary>
/// Aynı süreçteki <see cref="IIntegrationEventHandler{TEvent}"/>'lara iletir. Her işleyici kendi DI kapsamında çalışır;
/// başarılı işleyiciler <see cref="OutboxConsumer"/> olarak işaretlenir, yeniden denemede yalnızca başarısızlar çalışır.
/// </summary>
public sealed class InProcessOutboxDispatcher(IServiceScopeFactory scopeFactory, TimeProvider timeProvider) : IOutboxDispatcher
{
    public async Task DispatchAsync(OutboxDispatchContext context, CancellationToken cancellationToken)
    {
        var (db, message, integrationEvent) = context;
        var handlerType = typeof(IIntegrationEventHandler<>).MakeGenericType(integrationEvent.GetType());
        var handleMethod = handlerType.GetMethod(nameof(IIntegrationEventHandler<IIntegrationEvent>.HandleAsync))!;

        var done = (await db.OutboxConsumers
            .Where(c => c.MessageId == message.Id)
            .Select(c => c.Consumer)
            .ToListAsync(cancellationToken)).ToHashSet();

        List<Type> handlerTypes;
        await using (var probe = scopeFactory.CreateAsyncScope())
        {
            handlerTypes = probe.ServiceProvider.GetServices(handlerType).Select(h => h!.GetType()).ToList();
        }

        foreach (var concrete in handlerTypes)
        {
            var consumerName = concrete.FullName!;
            if (done.Contains(consumerName))
            {
                continue;
            }

            // Her işleyici kendi kapsamında, kendi modülünün DbContext'iyle çalışır.
            await using var handlerScope = scopeFactory.CreateAsyncScope();
            var handler = handlerScope.ServiceProvider.GetServices(handlerType).First(h => h!.GetType() == concrete)!;
            await (Task)handleMethod.Invoke(handler, [integrationEvent, cancellationToken])!;

            db.OutboxConsumers.Add(new OutboxConsumer
            {
                MessageId = message.Id,
                Consumer = consumerName,
                ProcessedAt = timeProvider.GetUtcNow(),
            });
            await db.SaveChangesAsync(cancellationToken);
        }
    }
}

public static class OutboxExtensions
{
    /// <summary>Outbox ayarlarını ve (başka dağıtıcı kayıtlı değilse) süreç içi dağıtıcıyı kaydeder.</summary>
    public static IServiceCollection AddOzFwOutbox(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IOutboxDispatcher, InProcessOutboxDispatcher>();
        services.AddOptions<OutboxOptions>().BindConfiguration(OutboxOptions.Section);

        return services;
    }

    /// <summary>Süreç içi dağıtıcı yerine başka bir dağıtıcı (ör. broker) kullanır.</summary>
    public static IServiceCollection UseOutboxDispatcher<TDispatcher>(this IServiceCollection services)
        where TDispatcher : class, IOutboxDispatcher
    {
        services.RemoveAll<IOutboxDispatcher>();
        services.AddSingleton<IOutboxDispatcher, TDispatcher>();
        return services;
    }

    public static IServiceCollection AddIntegrationEventHandler<TEvent, THandler>(this IServiceCollection services)
        where TEvent : IIntegrationEvent
        where THandler : class, IIntegrationEventHandler<TEvent>
    {
        services.AddScoped<IIntegrationEventHandler<TEvent>, THandler>();
        services.AddSingleton(new IntegrationEventSubscription(typeof(TEvent)));
        return services;
    }
}

/// <summary>Bu süreçte işleyicisi olan olay tipi (broker tüketicisi kuyruk bağlarını buradan kurar).</summary>
public sealed record IntegrationEventSubscription(Type EventType);
