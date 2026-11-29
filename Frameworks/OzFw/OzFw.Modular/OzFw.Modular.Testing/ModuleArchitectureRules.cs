using System.Reflection;
using NetArchTest.Rules;
using OzFw.Modular.Modules;

namespace OzFw.Modular.Testing;

/// <summary>
/// Modül sınırlarını doğrulayan kurallar. Her kural ihlal listesini döner; boş liste = geçti.
/// Kural düzeni: <c>&lt;Kök&gt;.Modules.&lt;Modül&gt;</c> iç assembly'si (Domain/Application/Infrastructure/Api klasörleri)
/// ve <c>&lt;Kök&gt;.Modules.&lt;Modül&gt;.Contracts</c> dış sözleşmesi.
/// </summary>
public static class ModuleArchitectureRules
{
    public static readonly string[] InternalLayers = ["Domain", "Application", "Infrastructure", "Api"];

    /// <summary>Modül, başka bir modülün iç assembly'sine referans vermez (yalnızca Contracts'ına verebilir).</summary>
    public static IReadOnlyList<string> ReferencesToOtherModules(IOzFwModule module, IReadOnlyList<IOzFwModule> all)
    {
        var others = all.Where(m => m.Name != module.Name).Select(m => m.Assembly.GetName().Name!).ToHashSet();
        return module.Assembly.GetReferencedAssemblies()
            .Select(a => a.Name!)
            .Where(others.Contains)
            .ToList();
    }

    /// <summary>Modülün tipleri başka modüllerin iç namespace'lerini kullanmaz.</summary>
    public static IReadOnlyList<string> UsesOtherModulesInternals(IOzFwModule module, IReadOnlyList<IOzFwModule> all, string rootNamespace)
    {
        var forbidden = all.Where(m => m.Name != module.Name)
            .SelectMany(m => InternalLayers.Select(layer => $"{rootNamespace}.Modules.{m.Name}.{layer}"))
            .ToArray();

        return Failing(Types.InAssembly(module.Assembly)
            .That().ResideInNamespace($"{rootNamespace}.Modules.{module.Name}")
            .ShouldNot().HaveDependencyOnAny(forbidden)
            .GetResult());
    }

    /// <summary>Domain katmanı EF Core, ASP.NET Core, Npgsql, OzFw.Modular altyapısı ve modülün diğer katmanlarına bağlı değildir.</summary>
    public static IReadOnlyList<string> DomainDependsOnInfrastructure(IOzFwModule module, string rootNamespace)
    {
        var prefix = $"{rootNamespace}.Modules.{module.Name}";
        return Failing(Types.InAssembly(module.Assembly)
            .That().ResideInNamespace($"{prefix}.Domain")
            .ShouldNot().HaveDependencyOnAny(
                "Microsoft.EntityFrameworkCore", "Microsoft.AspNetCore", "Npgsql",
                "OzFw.Modular.Persistence", "OzFw.Modular.Outbox", "OzFw.Modular.Web", "OzFw.Modular.Security",
                $"{prefix}.Infrastructure", $"{prefix}.Application", $"{prefix}.Api")
            .GetResult());
    }

    /// <summary>Contracts assembly'si yalnızca OzFw.Modular.Abstractions ve diğer Contracts'lara bağlıdır.</summary>
    public static IReadOnlyList<string> ContractsDependencies(Assembly contracts, string rootNamespace) =>
        contracts.GetReferencedAssemblies()
            .Select(a => a.Name!)
            .Where(n => n.StartsWith(rootNamespace + ".", StringComparison.Ordinal) || n.StartsWith("OzFw.", StringComparison.Ordinal))
            .Where(n => n != "OzFw.Modular.Abstractions" && !n.EndsWith(".Contracts", StringComparison.Ordinal))
            .ToList();

    private static IReadOnlyList<string> Failing(TestResult result) =>
        result.IsSuccessful ? [] : (result.FailingTypeNames ?? []).ToList();
}
