using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OzFw.Modular.Modules;
using OzFw.Modular.Persistence;

namespace OzFw.Modular.Tests;

/// <summary>Üretilen modüllerin kullandığı genişleme noktaları (Aşama 2).</summary>
public class ExtensionPointTests
{
    private sealed class DepoDogrulayici(Guid bilinen) : IExternalReferenceValidator
    {
        public bool CanValidate(string module, string entity) => (module, entity) == ("Organizasyon", "Depo");

        public Task<bool> ExistsAsync(string module, string entity, Guid id, CancellationToken cancellationToken) =>
            Task.FromResult(id == bilinen);
    }

    private sealed class InMemorySaglayici : IModuleDatabaseProvider
    {
        public List<string> Cagrilar { get; } = [];

        public void Configure(string moduleName, string schema, DbContextOptionsBuilder options)
        {
            Cagrilar.Add($"{moduleName}/{schema}");
            options.UseInMemoryDatabase(moduleName + Guid.NewGuid());
        }
    }

    [Fact]
    public async Task Modul_disi_referans_dogrulayicisi_yoksa_kabul_edilir()
    {
        var depo = Guid.CreateVersion7();
        var ct = TestContext.Current.CancellationToken;
        var referanslar = new ExternalReferences([new DepoDogrulayici(depo)]);

        Assert.True(await referanslar.ExistsAsync("Organizasyon", "Depo", depo, ct));
        Assert.False(await referanslar.ExistsAsync("Organizasyon", "Depo", Guid.NewGuid(), ct));
        Assert.True(await referanslar.ExistsAsync("Organizasyon", "Depo", null, ct));
        Assert.True(await referanslar.ExistsAsync("Cari", "Hesap", Guid.NewGuid(), ct));
    }

    [Fact]
    public async Task Host_duzeyindeki_veritabani_saglayicisi_npgsqlin_yerine_gecer_ve_migration_atlanir()
    {
        var saglayici = new InMemorySaglayici();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        services.AddSingleton<IModuleDatabaseProvider>(saglayici);
        services.AddModuleDbContext<TestDbContext>("Deneme", "deneme", o => o.AddOutboxProcessor = false);

        await using var sp = services.BuildServiceProvider();
        using var scope = sp.CreateScope();

        // Bağlantı dizesi yokken bile çalışır: sağlayıcı DI'dan gelir; InMemory'de migration yoktur
        await scope.ServiceProvider.MigrateModuleAsync<TestDbContext>(TestContext.Current.CancellationToken);
        Assert.False(scope.ServiceProvider.GetRequiredService<TestDbContext>().Database.IsRelational());
        Assert.Equal(["Deneme/deneme"], saglayici.Cagrilar);
    }

    [Fact]
    public async Task Numara_serisi_donem_basina_artar_ve_is_birimine_katilir()
    {
        var ct = TestContext.Current.CancellationToken;
        var options = new DbContextOptionsBuilder<TestDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;

        await using (var db = new TestDbContext(options))
        {
            // Aynı iş biriminde iki numara: izlenen satır kullanılır
            Assert.Equal("MF2026000001", await db.NextNumberAsync("MF", 2026, 6, ct));
            Assert.Equal("MF2026000002", await db.NextNumberAsync("MF", 2026, 6, ct));
            Assert.Equal("MF2027000001", await db.NextNumberAsync("MF", 2027, 6, ct));
            Assert.Equal("SY0001", await db.NextNumberAsync("SY", null, 4, ct));
            await db.SaveChangesAsync(ct);
        }

        await using (var db = new TestDbContext(options))
        {
            Assert.Equal("MF2026000003", await db.NextNumberAsync("MF", 2026, 6, ct));
            // Kaydedilmeyen numara harcanmaz
        }

        await using (var db = new TestDbContext(options))
        {
            Assert.Equal("MF2026000003", await db.NextNumberAsync("MF", 2026, 6, ct));
            Assert.Equal(3, await db.NumberSeries.CountAsync(ct));
        }
    }

    [Fact]
    public void Tasarim_zamani_secenekleri_npgsql_ve_snake_case_kullanir_xmin_belirteci_eklenir()
    {
        using var db = new TestDbContext(PersistenceExtensions.DesignTimeOptions<TestDbContext>("deneme", "Host=localhost;Database=yok"));

        var script = db.Database.GenerateCreateScript();
        Assert.Contains("CREATE TABLE deneme.number_series (", script);
        Assert.Contains("CREATE TABLE deneme.urunler (", script);
        Assert.DoesNotContain("xmin", script);
        Assert.True(db.Model.FindEntityType(typeof(Urun))!.FindProperty(Persistence.ModuleDbContext.ConcurrencyTokenProperty)!.IsConcurrencyToken);
        Assert.Null(db.Model.FindEntityType(typeof(Outbox.OutboxMessage))!.FindProperty(Persistence.ModuleDbContext.ConcurrencyTokenProperty));
    }
}
