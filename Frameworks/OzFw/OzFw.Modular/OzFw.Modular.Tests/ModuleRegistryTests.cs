using OzFw.Modular.Modules;

namespace OzFw.Modular.Tests;

public class ModuleRegistryTests
{
    private static FakeModule M(int index, string name, params string[] dependsOn) =>
        new(name, FakeModule.Assemblies[index], dependsOn: dependsOn);

    [Fact]
    public void Gecerli_topoloji_bagimliliklari_once_baslatir()
    {
        var registry = new ModuleRegistry([M(0, "Satis", "Stok", "Cari"), M(1, "Stok", "Organizasyon"), M(2, "Cari"), M(3, "Organizasyon")]);

        Assert.Equal(["Organizasyon", "Stok", "Cari", "Satis"], registry.InitializationOrder.Select(m => m.Name));
        Assert.Equal(["Satis", "Stok", "Cari", "Organizasyon"], registry.All.Select(m => m.Name));
        Assert.Equal("stok", registry.Find("STOK")!.Schema);
        Assert.Equal("Cari", registry.FindModuleName(FakeModule.Assemblies[2]));
    }

    [Fact]
    public void Eksik_bagimlilik_bildirilir()
    {
        var problems = ModuleRegistry.Validate([M(0, "Satis", "Stok"), M(1, "Cari")]);

        var problem = Assert.Single(problems);
        Assert.Contains("'Satis' modülü 'Stok' modülüne bağımlı", problem);
    }

    [Fact]
    public void Baska_hostta_calisan_bagimlilik_uzak_modul_olarak_kabul_edilir()
    {
        // Mikroservis topolojisi: Stok bu host'ta, Organizasyon başka host'ta (Contracts HTTP istemcisiyle)
        var registry = new ModuleRegistry([M(0, "Satis", "Stok"), M(1, "Stok", "Organizasyon")], ["Organizasyon"]);

        Assert.Equal(["Stok", "Satis"], registry.InitializationOrder.Select(m => m.Name));
        Assert.Equal(["Organizasyon"], registry.RemoteModules);
        Assert.Null(registry.Find("Organizasyon"));

        Assert.Contains(ModuleRegistry.Validate([M(0, "Stok")], ["stok"]), p => p.Contains("hem bu host'ta hem uzak"));
    }

    [Fact]
    public void Yinelenen_ad_sema_ve_assembly_bildirilir()
    {
        var problems = ModuleRegistry.Validate(
        [
            M(0, "Stok"),
            new FakeModule("stok", FakeModule.Assemblies[1]),
            new FakeModule("Depo", FakeModule.Assemblies[2], schema: "cari"),
            new FakeModule("Cari", FakeModule.Assemblies[2]),
        ]);

        Assert.Contains(problems, p => p.Contains("birden fazla kez listelenmiş"));
        Assert.Contains(problems, p => p.Contains("'cari' şemasını birden fazla modül kullanıyor"));
        Assert.Contains(problems, p => p.Contains("aynı assembly'de"));
    }

    [Fact]
    public void Dongusel_bagimlilik_bildirilir_ve_kayit_reddedilir()
    {
        IOzFwModule[] modules = [M(0, "A", "B"), M(1, "B", "C"), M(2, "C", "A"), M(3, "D")];

        var ex = Assert.Throws<ModuleTopologyException>(() => new ModuleRegistry(modules));

        var problem = Assert.Single(ex.Problems);
        Assert.Contains("A -> B -> C -> A", problem);
    }
}
