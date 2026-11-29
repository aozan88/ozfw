using OzFw.Modular.Modules;
using OzFw.Modular.Testing;
using OzFwTest.Modules.Ornek;

namespace OzFw.Modular.Tests;

public class ArchitectureRuleTests
{
    private const string Root = "OzFwTest";

    private static readonly IOzFwModule Ornek = new OrnekModule();
    private static readonly IOzFwModule Bozuk = new FakeModule("Bozuk", typeof(OrnekModule).Assembly);

    [Fact]
    public void Baska_modulun_ic_assemblysine_referans_yakalanir()
    {
        var abstractions = new FakeModule("Abstractions", typeof(Entity).Assembly);

        Assert.Equal(["OzFw.Modular.Abstractions"], ModuleArchitectureRules.ReferencesToOtherModules(Ornek, [Ornek, abstractions]));
        Assert.Empty(ModuleArchitectureRules.ReferencesToOtherModules(Ornek, [Ornek]));
    }

    [Fact]
    public void Baska_modulun_ic_namespaceine_erisim_yakalanir() =>
        Assert.Equal(
            ["OzFwTest.Modules.Ornek.Application.SizintiYapan"],
            ModuleArchitectureRules.UsesOtherModulesInternals(Ornek, [Ornek, Bozuk], Root));

    [Fact]
    public void Domainin_altyapiya_bagimliligi_yakalanir()
    {
        Assert.Empty(ModuleArchitectureRules.DomainDependsOnInfrastructure(Ornek, Root));
        Assert.Equal(
            ["OzFwTest.Modules.Bozuk.Domain.BozukVarlik"],
            ModuleArchitectureRules.DomainDependsOnInfrastructure(Bozuk, Root));
    }

    [Fact]
    public void Contracts_yalnizca_abstractions_ve_diger_contractslara_baglanir()
    {
        // OzFw.Modular yalnızca Abstractions'a bağlı → Contracts kuralına uyar; Testing ise OzFw.Modular'a bağlı → uymaz.
        Assert.Empty(ModuleArchitectureRules.ContractsDependencies(typeof(ModuleRegistry).Assembly, Root));
        Assert.Equal(["OzFw.Modular"], ModuleArchitectureRules.ContractsDependencies(typeof(ModuleArchitectureRules).Assembly, Root));
    }
}
