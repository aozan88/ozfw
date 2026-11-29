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
}
