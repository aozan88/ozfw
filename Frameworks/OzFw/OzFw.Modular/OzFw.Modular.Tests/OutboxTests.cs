using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OzFw.Modular.Outbox;
using OzFw.Modular.Persistence;

namespace OzFw.Modular.Tests;

/// <summary>İşleyicilerin kaç kez çağrıldığını ve sıradaki çağrının hata verip vermeyeceğini tutar.</summary>
internal sealed class HandlerLog
{
    public Dictionary<string, int> Calls { get; } = [];
    public HashSet<string> Failing { get; } = [];

    public void Hit(string handler)
    {
        Calls[handler] = Calls.GetValueOrDefault(handler) + 1;
        if (Failing.Contains(handler))
        {
            throw new InvalidOperationException($"{handler} geçici hata");
        }
    }
}

internal sealed class StokKartiAcici(HandlerLog log) : IIntegrationEventHandler<UrunOlusturuldu>
{
    public Task HandleAsync(UrunOlusturuldu e, CancellationToken ct)
    {
        log.Hit(nameof(StokKartiAcici));
        return Task.CompletedTask;
    }
}

internal sealed class FiyatListesiGuncelleyici(HandlerLog log) : IIntegrationEventHandler<UrunOlusturuldu>
{
    public Task HandleAsync(UrunOlusturuldu e, CancellationToken ct)
    {
        log.Hit(nameof(FiyatListesiGuncelleyici));
        return Task.CompletedTask;
    }
}

internal sealed class KayitTutanDagitici : IOutboxDispatcher
{
    public List<IIntegrationEvent> Sent { get; } = [];

    public Task DispatchAsync(OutboxDispatchContext context, CancellationToken cancellationToken)
    {
        Sent.Add(context.Event);
        return Task.CompletedTask;
    }
}

public sealed class OutboxTests : IAsyncDisposable
{
    private static readonly DateTimeOffset Start = new(2026, 11, 29, 9, 0, 0, TimeSpan.Zero);

    private readonly ManualTimeProvider _time = new(Start);
    private readonly HandlerLog _log = new();
    private ServiceProvider? _provider;

    private ServiceProvider Build(Action<IServiceCollection>? extra = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        services.AddSingleton<TimeProvider>(_time);
        services.AddSingleton(_log);

        var database = Guid.NewGuid().ToString();
        services.AddModuleDbContext<TestDbContext>("Deneme", "deneme", o =>
        {
            o.UseDatabase = (_, builder) => builder.UseInMemoryDatabase(database);
            o.AddHealthCheck = false;
        });
        services.AddIntegrationEventHandler<UrunOlusturuldu, StokKartiAcici>();
        services.AddIntegrationEventHandler<UrunOlusturuldu, FiyatListesiGuncelleyici>();
        extra?.Invoke(services);

        return _provider = services.BuildServiceProvider();
    }

    private async Task<T> WithDb<T>(Func<TestDbContext, Task<T>> action)
    {
        await using var scope = _provider!.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<TestDbContext>());
    }

    private async Task<Guid> UrunEkle(string kod) => await WithDb(async db =>
    {
        var urun = new Urun(kod);
        db.Urunler.Add(urun);
        db.AddIntegrationEvent(new UrunOlusturuldu(urun.Id, kod));
        await db.SaveChangesAsync();
        return urun.Id;
    });

    private Task<OutboxMessage> Mesaj() => WithDb(db => db.OutboxMessages.SingleAsync());

    [Fact]
    public async Task Olay_veriyle_ayni_kayitta_yazilir_ve_tum_islemcilere_iletilir()
    {
        var processor = Build().GetRequiredService<OutboxProcessor<TestDbContext>>();
        var urunId = await UrunEkle("U-1");

        var bekleyen = await Mesaj();
        Assert.Null(bekleyen.ProcessedAt);
        Assert.Contains(urunId.ToString(), bekleyen.Payload);

        Assert.Equal(1, await processor.ProcessBatchAsync(TestContext.Current.CancellationToken));

        Assert.Equal(1, _log.Calls[nameof(StokKartiAcici)]);
        Assert.Equal(1, _log.Calls[nameof(FiyatListesiGuncelleyici)]);
        Assert.Equal(Start, (await Mesaj()).ProcessedAt);
        Assert.Equal(2, await WithDb(db => db.OutboxConsumers.CountAsync()));
        Assert.Equal(0, await processor.ProcessBatchAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Basarisiz_islemci_geri_cekilmeyle_yeniden_denenir_basarili_olan_tekrar_calismaz()
    {
        var processor = Build().GetRequiredService<OutboxProcessor<TestDbContext>>();
        var ct = TestContext.Current.CancellationToken;
        await UrunEkle("U-2");
        _log.Failing.Add(nameof(FiyatListesiGuncelleyici));

        await processor.ProcessBatchAsync(ct);

        var mesaj = await Mesaj();
        Assert.Null(mesaj.ProcessedAt);
        Assert.Equal(1, mesaj.AttemptCount);
        Assert.Equal(Start.AddSeconds(2), mesaj.NextAttemptAt);
        Assert.Contains("geçici hata", mesaj.Error);

        // Geri çekilme süresi dolmadan yeniden denenmez.
        Assert.Equal(0, await processor.ProcessBatchAsync(ct));

        _time.Advance(TimeSpan.FromSeconds(3));
        _log.Failing.Clear();
        Assert.Equal(1, await processor.ProcessBatchAsync(ct));

        Assert.Equal(1, _log.Calls[nameof(StokKartiAcici)]);
        Assert.Equal(2, _log.Calls[nameof(FiyatListesiGuncelleyici)]);
        mesaj = await Mesaj();
        Assert.NotNull(mesaj.ProcessedAt);
        Assert.Null(mesaj.Error);
    }

    [Fact]
    public async Task Deneme_siniri_asilan_mesaj_birakilir()
    {
        var processor = Build(s => s.Configure<OutboxOptions>(o => o.MaxAttempts = 2))
            .GetRequiredService<OutboxProcessor<TestDbContext>>();
        var ct = TestContext.Current.CancellationToken;
        await UrunEkle("U-3");
        _log.Failing.Add(nameof(StokKartiAcici));

        for (var i = 0; i < 4; i++)
        {
            await processor.ProcessBatchAsync(ct);
            _time.Advance(TimeSpan.FromMinutes(1));
        }

        Assert.Equal(2, (await Mesaj()).AttemptCount);
        Assert.Equal(2, _log.Calls[nameof(StokKartiAcici)]);
    }

    [Fact]
    public async Task Dagitici_degistirilebilir()
    {
        var provider = Build(s => s.UseOutboxDispatcher<KayitTutanDagitici>());
        var processor = provider.GetRequiredService<OutboxProcessor<TestDbContext>>();
        var dagitici = Assert.IsType<KayitTutanDagitici>(provider.GetRequiredService<IOutboxDispatcher>());
        await UrunEkle("U-4");

        await processor.ProcessBatchAsync(TestContext.Current.CancellationToken);

        var olay = Assert.IsType<UrunOlusturuldu>(Assert.Single(dagitici.Sent));
        Assert.Equal("U-4", olay.Kod);
        Assert.Empty(_log.Calls);
        Assert.NotNull((await Mesaj()).ProcessedAt);
    }

    [Fact]
    public async Task Inbox_ayni_olayi_bir_kez_isletir()
    {
        Build();
        var olay = new UrunOlusturuldu(Guid.NewGuid(), "U-5");

        var sonuclar = await WithDb(async db =>
        {
            var ilk = await db.TryBeginInboxAsync(olay, "Isleyici", TestContext.Current.CancellationToken);
            var ayniKapsamda = await db.TryBeginInboxAsync(olay, "Isleyici", TestContext.Current.CancellationToken);
            await db.SaveChangesAsync();
            return (ilk, ayniKapsamda);
        });

        Assert.True(sonuclar.ilk);
        Assert.False(sonuclar.ayniKapsamda);
        Assert.False(await WithDb(db => db.TryBeginInboxAsync(olay, "Isleyici", TestContext.Current.CancellationToken)));
        Assert.True(await WithDb(db => db.TryBeginInboxAsync(olay, "BaskaIsleyici", TestContext.Current.CancellationToken)));
    }

    [Fact]
    public async Task Denetim_alanlari_doldurulur_ve_silinen_kayit_gizlenir()
    {
        Build();
        var id = await UrunEkle("U-6");

        var urun = await WithDb(db => db.Urunler.SingleAsync(u => u.Id == id));
        Assert.Equal(Start, urun.CreatedAt);
        Assert.Null(urun.UpdatedAt);

        _time.Advance(TimeSpan.FromHours(1));
        await WithDb(async db =>
        {
            var u = await db.Urunler.SingleAsync(x => x.Id == id);
            u.Rename("U-6B");
            return await db.SaveChangesAsync();
        });
        Assert.Equal(Start.AddHours(1), (await WithDb(db => db.Urunler.SingleAsync(u => u.Id == id))).UpdatedAt);

        await WithDb(async db =>
        {
            (await db.Urunler.SingleAsync(x => x.Id == id)).MarkDeleted();
            return await db.SaveChangesAsync();
        });
        Assert.False(await WithDb(db => db.Urunler.AnyAsync()));
        Assert.True(await WithDb(db => db.Urunler.IgnoreQueryFilters().AnyAsync()));
    }

    [Fact]
    public async Task Sema_ve_anahtar_konvansiyonlari_uygulanir()
    {
        Build();

        var model = await WithDb(db => Task.FromResult(db.Model));
        var urun = model.FindEntityType(typeof(Urun))!;

        Assert.Equal("deneme", model.GetDefaultSchema());
        Assert.Equal(ValueGenerated.Never, urun.FindPrimaryKey()!.Properties.Single().ValueGenerated);
        Assert.Equal("created_at", urun.FindProperty(nameof(Urun.CreatedAt))!.GetColumnName());
        Assert.Equal("outbox_messages", model.FindEntityType(typeof(OutboxMessage))!.GetTableName());
    }

    public async ValueTask DisposeAsync()
    {
        if (_provider is not null)
        {
            await _provider.DisposeAsync();
        }
    }
}
