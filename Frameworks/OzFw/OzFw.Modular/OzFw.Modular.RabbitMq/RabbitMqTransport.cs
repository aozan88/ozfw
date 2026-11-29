using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OzFw.Modular.Outbox;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace OzFw.Modular.RabbitMq;

public sealed class RabbitMqOptions
{
    public const string Section = "RabbitMq";

    /// <summary>amqp://kullanici:parola@sunucu:5672/vhost</summary>
    public string Uri { get; set; } = "amqp://guest:guest@localhost:5672/";

    /// <summary>Olayların yayımlandığı topic exchange; yönlendirme anahtarı olay tipinin tam adıdır.</summary>
    public string Exchange { get; set; } = "ozfw.olaylar";

    /// <summary>Bu servisin kuyruk adı eki (ozfw.&lt;servis&gt;). Verilmezse uygulama adı.</summary>
    public string? Service { get; set; }

    public ushort PrefetchCount { get; set; } = 16;
}

/// <summary>Süreç başına tek RabbitMQ bağlantısı (kanallar işlem başına açılır).</summary>
public sealed class RabbitMqConnection(IOptions<RabbitMqOptions> options) : IAsyncDisposable, IDisposable
{
    public void Dispose() => DisposeAsync().AsTask().GetAwaiter().GetResult();

    private readonly SemaphoreSlim _lock = new(1, 1);
    private IConnection? _connection;

    public async Task<IConnection> GetAsync(CancellationToken ct)
    {
        if (_connection is { IsOpen: true })
            return _connection;
        await _lock.WaitAsync(ct);
        try
        {
            if (_connection is not { IsOpen: true })
                _connection = await new ConnectionFactory { Uri = new Uri(options.Value.Uri), ClientProvidedName = "ozfw" }.CreateConnectionAsync(ct);
            return _connection;
        }
        finally
        {
            _lock.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_connection != null)
            await _connection.DisposeAsync();
        _lock.Dispose();
    }

    internal static async Task DeclareExchangesAsync(IChannel channel, RabbitMqOptions o, CancellationToken ct)
    {
        await channel.ExchangeDeclareAsync(o.Exchange, ExchangeType.Topic, durable: true, cancellationToken: ct);
        await channel.ExchangeDeclareAsync(o.Exchange + ".hatali", ExchangeType.Fanout, durable: true, cancellationToken: ct);
    }
}

/// <summary>
/// Outbox dağıtıcısı: olayı (yük + tip) exchange'e yayımlar, yayıncı onayını bekler. Onay gelmezse hata fırlatır ve
/// outbox mesajı yeniden denenir (en az bir kez teslim; tüketici tarafında inbox tekrarı eler).
/// </summary>
public sealed class RabbitMqOutboxDispatcher(RabbitMqConnection connection, IOptions<RabbitMqOptions> options) : IOutboxDispatcher
{
    private readonly SemaphoreSlim _lock = new(1, 1);
    private IChannel? _channel;

    public async Task DispatchAsync(OutboxDispatchContext context, CancellationToken cancellationToken)
    {
        var o = options.Value;
        await _lock.WaitAsync(cancellationToken);
        try
        {
            if (_channel is not { IsOpen: true })
            {
                var conn = await connection.GetAsync(cancellationToken);
                _channel = await conn.CreateChannelAsync(new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true), cancellationToken);
                await RabbitMqConnection.DeclareExchangesAsync(_channel, o, cancellationToken);
            }

            var properties = new BasicProperties
            {
                MessageId = context.Event.EventId.ToString(),
                Type = context.Message.Type,
                ContentType = "application/json",
                DeliveryMode = DeliveryModes.Persistent,
                Timestamp = new AmqpTimestamp(context.Event.OccurredAt.ToUnixTimeSeconds()),
            };
            await _channel.BasicPublishAsync(o.Exchange, context.Event.GetType().FullName!, mandatory: false, properties,
                Encoding.UTF8.GetBytes(context.Message.Payload), cancellationToken);
        }
        finally
        {
            _lock.Release();
        }
    }
}

/// <summary>
/// Bu süreçte işleyicisi olan olay tiplerini servisin kuyruğuna bağlar ve gelen olayları işleyicilere iletir (her
/// işleyici kendi kapsamında; inbox aynı olayın ikinci kez işlenmesini engeller). Başarısız mesaj bir kez yeniden
/// denenir, yine başarısızsa ozfw.&lt;servis&gt;.hatali kuyruğuna düşer.
/// </summary>
public sealed class RabbitMqConsumer(
    RabbitMqConnection connection,
    IOptions<RabbitMqOptions> options,
    IEnumerable<IntegrationEventSubscription> subscriptions,
    IServiceScopeFactory scopeFactory,
    IHostEnvironment environment,
    ILogger<RabbitMqConsumer> logger) : BackgroundService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public string QueueName => "ozfw." + (options.Value.Service ?? environment.ApplicationName).ToLowerInvariant();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var eventTypes = subscriptions.Select(s => s.EventType).Distinct().ToList();
        if (eventTypes.Count == 0)
            return;

        var o = options.Value;
        var conn = await connection.GetAsync(stoppingToken);
        var channel = await conn.CreateChannelAsync(cancellationToken: stoppingToken);
        await RabbitMqConnection.DeclareExchangesAsync(channel, o, stoppingToken);
        await channel.QueueDeclareAsync(QueueName + ".hatali", durable: true, exclusive: false, autoDelete: false, cancellationToken: stoppingToken);
        await channel.QueueBindAsync(QueueName + ".hatali", o.Exchange + ".hatali", "", cancellationToken: stoppingToken);
        await channel.QueueDeclareAsync(QueueName, durable: true, exclusive: false, autoDelete: false,
            arguments: new Dictionary<string, object?> { ["x-dead-letter-exchange"] = o.Exchange + ".hatali" }, cancellationToken: stoppingToken);
        foreach (var type in eventTypes)
            await channel.QueueBindAsync(QueueName, o.Exchange, type.FullName!, cancellationToken: stoppingToken);
        await channel.BasicQosAsync(0, o.PrefetchCount, global: false, stoppingToken);

        var types = eventTypes.ToDictionary(t => t.FullName!);
        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += async (_, ea) =>
        {
            try
            {
                if (!types.TryGetValue(ea.RoutingKey, out var eventType))
                    throw new InvalidOperationException($"Bilinmeyen olay tipi: {ea.RoutingKey}");
                var integrationEvent = (IIntegrationEvent)(JsonSerializer.Deserialize(ea.Body.Span, eventType, Json)
                    ?? throw new InvalidOperationException("Olay yükü boş."));
                await DispatchAsync(eventType, integrationEvent, stoppingToken);
                await channel.BasicAckAsync(ea.DeliveryTag, multiple: false, stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Olay işlenemedi ({RoutingKey}, {MessageId}); {Action}", ea.RoutingKey, ea.BasicProperties.MessageId,
                    ea.Redelivered ? "hatalı kuyruğuna" : "yeniden denenecek");
                await channel.BasicNackAsync(ea.DeliveryTag, multiple: false, requeue: !ea.Redelivered, stoppingToken);
            }
        };

        await channel.BasicConsumeAsync(QueueName, autoAck: false, consumer, stoppingToken);
        logger.LogInformation("RabbitMQ: {Queue} kuyruğu {Count} olay tipini dinliyor.", QueueName, eventTypes.Count);
        try
        {
            await Task.Delay(Timeout.Infinite, stoppingToken);
        }
        catch (OperationCanceledException)
        {
            // kapanış
        }
        await channel.CloseAsync();
    }

    private async Task DispatchAsync(Type eventType, IIntegrationEvent integrationEvent, CancellationToken ct)
    {
        var handlerType = typeof(IIntegrationEventHandler<>).MakeGenericType(eventType);
        var handle = handlerType.GetMethod(nameof(IIntegrationEventHandler<IIntegrationEvent>.HandleAsync))!;
        List<Type> concrete;
        await using (var probe = scopeFactory.CreateAsyncScope())
            concrete = probe.ServiceProvider.GetServices(handlerType).Select(h => h!.GetType()).ToList();

        foreach (var type in concrete)
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var handler = scope.ServiceProvider.GetServices(handlerType).First(h => h!.GetType() == type)!;
            await (Task)handle.Invoke(handler, [integrationEvent, ct])!;
        }
    }
}

public static class RabbitMqExtensions
{
    /// <summary>
    /// Olay taşımayı RabbitMQ'ya alır: outbox dağıtıcısı olayları yayımlar, tüketici bu süreçteki işleyicilere iletir.
    /// Modüller kaydedildikten SONRA çağrılmalı (süreç içi dağıtıcının yerine geçer).
    /// </summary>
    public static IServiceCollection AddOzFwRabbitMq(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<RabbitMqOptions>().Bind(configuration.GetSection(RabbitMqOptions.Section));
        services.AddSingleton<RabbitMqConnection>();
        services.UseOutboxDispatcher<RabbitMqOutboxDispatcher>();
        services.AddHostedService<RabbitMqConsumer>();
        return services;
    }
}
