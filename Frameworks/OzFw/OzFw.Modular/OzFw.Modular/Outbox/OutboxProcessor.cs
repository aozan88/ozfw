using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OzFw.Modular.Persistence;

namespace OzFw.Modular.Outbox;

/// <summary>
/// Bir modülün outbox'ını yoklar ve mesajları <see cref="IOutboxDispatcher"/>'a verir.
/// En az bir kez teslim: işleyiciler idempotent olmalı (bkz. <see cref="InboxExtensions.TryBeginInboxAsync"/>).
/// Tek örnek varsayımı: aynı modülü çalıştıran birden çok süreçte satır kilidi (SKIP LOCKED) gerekir.
/// </summary>
public sealed class OutboxProcessor<TContext>(
    IServiceScopeFactory scopeFactory,
    IOutboxDispatcher dispatcher,
    IOptions<OutboxOptions> options,
    TimeProvider timeProvider,
    ILogger<OutboxProcessor<TContext>> logger) : BackgroundService
    where TContext : ModuleDbContext
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        if (!settings.Enabled)
        {
            return;
        }

        var interval = TimeSpan.FromMilliseconds(settings.PollingIntervalMs);

        while (!stoppingToken.IsCancellationRequested)
        {
            int processed;
            try
            {
                processed = await ProcessBatchAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "{Context} outbox işlenirken hata", typeof(TContext).Name);
                processed = 0;
                await Task.Delay(interval * 5, timeProvider, stoppingToken);
            }

            if (processed < settings.BatchSize)
            {
                await Task.Delay(interval, timeProvider, stoppingToken);
            }
        }
    }

    /// <summary>Bir yığın mesajı işler ve işlenen (başarılı ya da başarısız) mesaj sayısını döner. Testlerden doğrudan çağrılabilir.</summary>
    public async Task<int> ProcessBatchAsync(CancellationToken ct)
    {
        var settings = options.Value;
        await using var scope = scopeFactory.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<TContext>();
        var now = timeProvider.GetUtcNow();

        var messages = await context.OutboxMessages
            .Where(m => m.ProcessedAt == null && m.AttemptCount < settings.MaxAttempts
                        && (m.NextAttemptAt == null || m.NextAttemptAt <= now))
            .OrderBy(m => m.OccurredAt)
            .Take(settings.BatchSize)
            .ToListAsync(ct);

        foreach (var message in messages)
        {
            try
            {
                var integrationEvent = Deserialize(message);
                await dispatcher.DispatchAsync(new OutboxDispatchContext(context, message, integrationEvent), ct);
                message.MarkProcessed(timeProvider.GetUtcNow());
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Outbox mesajı işlenemedi: {MessageId} {Type}", message.Id, message.Type);
                message.MarkFailed(timeProvider.GetUtcNow(), ex.ToString());
            }

            await context.SaveChangesAsync(ct);
        }

        return messages.Count;
    }

    private static IIntegrationEvent Deserialize(OutboxMessage message)
    {
        var eventType = Type.GetType(message.Type)
            ?? throw new InvalidOperationException($"Olay tipi bulunamadı: {message.Type}");
        return JsonSerializer.Deserialize(message.Payload, eventType, OutboxMessage.JsonOptions) as IIntegrationEvent
            ?? throw new InvalidOperationException($"Olay çözümlenemedi: {message.Id}");
    }
}
