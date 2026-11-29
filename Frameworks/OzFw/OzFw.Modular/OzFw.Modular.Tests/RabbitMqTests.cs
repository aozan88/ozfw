using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OzFw.Modular.Outbox;
using OzFw.Modular.RabbitMq;

namespace OzFw.Modular.Tests;

/// <summary>Mikroservis olay taşıma (Aşama 5b): iki ayrı servis RabbitMQ üzerinden olay alışverişi yapar.</summary>
public class RabbitMqTests
{
    private sealed class Ortam(string ad) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Production";
        public string ApplicationName { get; set; } = ad;
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = null!;
    }

    private static ServiceProvider Servis(string ad, string uri, string exchange, Action<IServiceCollection>? ekle = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IHostEnvironment>(new Ortam(ad));
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["RabbitMq:Uri"] = uri,
            ["RabbitMq:Exchange"] = exchange,
        }).Build();
        services.AddSingleton<IConfiguration>(configuration);
        ekle?.Invoke(services);
        services.AddOzFwRabbitMq(configuration);
        return services.BuildServiceProvider();
    }

    /// <summary>OZFW_TEST_RABBITMQ (ör. amqp://guest:guest@localhost:5672/) tanımlıysa çalışır.</summary>
    [Fact]
    public async Task Bir_servisin_outbox_olayi_digerinin_isleyicisine_kuyruktan_ulasir()
    {
        var uri = Environment.GetEnvironmentVariable("OZFW_TEST_RABBITMQ");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(uri), "OZFW_TEST_RABBITMQ tanımlı değil.");
        var ct = TestContext.Current.CancellationToken;
        var exchange = "ozfw.test." + Guid.NewGuid().ToString("N")[..8];
        var log = new HandlerLog();

        await using var tuketici = Servis("katalog-" + Guid.NewGuid().ToString("N")[..6], uri!, exchange, s =>
        {
            s.AddSingleton(log);
            s.AddIntegrationEventHandler<UrunOlusturuldu, StokKartiAcici>();
            s.AddIntegrationEventHandler<UrunOlusturuldu, FiyatListesiGuncelleyici>();
        });
        var consumer = tuketici.GetServices<IHostedService>().OfType<RabbitMqConsumer>().Single();
        await consumer.StartAsync(ct);

        await using var yayinci = Servis("urun", uri!, exchange);
        Assert.IsType<RabbitMqOutboxDispatcher>(yayinci.GetRequiredService<IOutboxDispatcher>());
        await using var db = new TestDbContext(new DbContextOptionsBuilder<TestDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        // Kuyruk bağları kurulana kadar bekle; sonra olayı yayımla
        var olay = new UrunOlusturuldu(Guid.NewGuid(), "U-1");
        for (var deneme = 0; deneme < 50 && log.Calls.GetValueOrDefault(nameof(StokKartiAcici)) == 0; deneme++)
        {
            if (deneme % 10 == 0)
                await yayinci.GetRequiredService<IOutboxDispatcher>().DispatchAsync(new OutboxDispatchContext(db, OutboxMessage.From(olay), olay), ct);
            await Task.Delay(100, ct);
        }

        Assert.True(log.Calls.GetValueOrDefault(nameof(StokKartiAcici)) >= 1, "Olay tüketiciye ulaşmadı");
        Assert.True(log.Calls.GetValueOrDefault(nameof(FiyatListesiGuncelleyici)) >= 1);
        await consumer.StopAsync(ct);
    }

    [Fact]
    public void RabbitMq_dagiticisi_surec_ici_dagiticinin_yerine_gecer_ve_abonelikler_kaydedilir()
    {
        using var sp = Servis("x", "amqp://guest:guest@localhost:5672/", "ozfw.olaylar", s =>
        {
            s.AddOzFwOutbox();
            s.AddSingleton(new HandlerLog());
            s.AddIntegrationEventHandler<UrunOlusturuldu, StokKartiAcici>();
        });
        Assert.IsType<RabbitMqOutboxDispatcher>(sp.GetRequiredService<IOutboxDispatcher>());
        Assert.Equal([typeof(UrunOlusturuldu)], sp.GetServices<IntegrationEventSubscription>().Select(x => x.EventType));
        Assert.Equal("ozfw.x", sp.GetServices<IHostedService>().OfType<RabbitMqConsumer>().Single().QueueName);
    }
}
