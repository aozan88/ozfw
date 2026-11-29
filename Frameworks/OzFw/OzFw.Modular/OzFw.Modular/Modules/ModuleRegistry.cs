using System.Reflection;

namespace OzFw.Modular.Modules;

/// <summary>Modül listesi geçersiz: yinelenen ad/şema/assembly, eksik ya da döngüsel bağımlılık.</summary>
public sealed class ModuleTopologyException(IReadOnlyList<string> problems)
    : Exception("Modül topolojisi geçersiz:" + Environment.NewLine + string.Join(Environment.NewLine, problems.Select(p => " - " + p)))
{
    public IReadOnlyList<string> Problems { get; } = problems;
}

/// <summary>Host'taki modüllerin doğrulanmış listesi (singleton).</summary>
public sealed class ModuleRegistry
{
    private readonly Dictionary<Assembly, IOzFwModule> _byAssembly;
    private readonly Dictionary<string, ModuleInfo> _byName;

    /// <param name="modules">Bu host'ta çalışan modüller.</param>
    /// <param name="remoteModules">
    /// Başka host'ta çalışan, bu host'taki modüllerin bağımlı olduğu modüller (mikroservis topolojisi). Bağımlılık
    /// denetiminde var sayılır; onlara Contracts HTTP istemcisiyle ulaşılır.
    /// </param>
    public ModuleRegistry(IReadOnlyList<IOzFwModule> modules, IReadOnlyCollection<string>? remoteModules = null)
    {
        RemoteModules = remoteModules?.ToList() ?? [];
        var problems = Validate(modules, RemoteModules);
        if (problems.Count > 0)
        {
            throw new ModuleTopologyException(problems);
        }

        All = modules;
        Modules = modules.Select(m => new ModuleInfo(m.Name, m.DisplayName, m.Schema, m.IsCore, m.DependsOn)).ToList();
        InitializationOrder = Order(modules);
        _byAssembly = modules.ToDictionary(m => m.Assembly);
        _byName = Modules.ToDictionary(m => m.Name, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Listelendiği sırayla modüller.</summary>
    public IReadOnlyList<IOzFwModule> All { get; }

    /// <summary>Bağımlılıklar önce gelecek şekilde (aksi hâlde listeleme sırası korunarak) modüller.</summary>
    public IReadOnlyList<IOzFwModule> InitializationOrder { get; }

    public IReadOnlyList<ModuleInfo> Modules { get; }

    /// <summary>Başka host'ta çalışan bağımlılıklar.</summary>
    public IReadOnlyList<string> RemoteModules { get; }

    public IOzFwModule? FindByAssembly(Assembly assembly) => _byAssembly.GetValueOrDefault(assembly);

    public string? FindModuleName(Assembly assembly) => FindByAssembly(assembly)?.Name;

    public ModuleInfo? Find(string name) => _byName.GetValueOrDefault(name);

    /// <summary>Topoloji hatalarını döner; boşsa liste geçerlidir.</summary>
    public static IReadOnlyList<string> Validate(IReadOnlyList<IOzFwModule> modules, IReadOnlyCollection<string>? remoteModules = null)
    {
        var problems = new List<string>();

        foreach (var group in modules.GroupBy(m => m.Name, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
        {
            problems.Add($"'{group.Key}' modülü birden fazla kez listelenmiş.");
        }

        foreach (var group in modules.GroupBy(m => m.Schema, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
        {
            problems.Add($"'{group.Key}' şemasını birden fazla modül kullanıyor: {string.Join(", ", group.Select(m => m.Name))}.");
        }

        foreach (var group in modules.GroupBy(m => m.Assembly).Where(g => g.Count() > 1))
        {
            problems.Add(
                $"{string.Join(", ", group.Select(m => m.Name))} modülleri aynı assembly'de ({group.Key.GetName().Name}); her modülün kendi assembly'si olmalı.");
        }

        var names = modules.Select(m => m.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var remote in remoteModules ?? [])
        {
            if (!names.Add(remote))
            {
                problems.Add($"'{remote}' modülü hem bu host'ta hem uzak olarak listelenmiş.");
            }
        }

        foreach (var module in modules)
        {
            foreach (var dependency in module.DependsOn.Where(d => !names.Contains(d)))
            {
                problems.Add($"'{module.Name}' modülü '{dependency}' modülüne bağımlı ama '{dependency}' bu host'ta yok.");
            }
        }

        // Döngü yalnızca ad kümesi tutarlıysa anlamlıdır.
        if (problems.Count == 0 && FindCycle(modules) is { } cycle)
        {
            problems.Add($"Döngüsel modül bağımlılığı: {string.Join(" -> ", cycle)}.");
        }

        return problems;
    }

    private static List<IOzFwModule> Order(IReadOnlyList<IOzFwModule> modules)
    {
        var byName = modules.ToDictionary(m => m.Name, StringComparer.OrdinalIgnoreCase);
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ordered = new List<IOzFwModule>();

        void Visit(IOzFwModule module)
        {
            if (!visited.Add(module.Name))
            {
                return;
            }

            foreach (var dependency in module.DependsOn.Where(byName.ContainsKey))
            {
                Visit(byName[dependency]);
            }

            ordered.Add(module);
        }

        foreach (var module in modules)
        {
            Visit(module);
        }

        return ordered;
    }

    private static List<string>? FindCycle(IReadOnlyList<IOzFwModule> modules)
    {
        var byName = modules.ToDictionary(m => m.Name, StringComparer.OrdinalIgnoreCase);
        var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var path = new List<string>();

        List<string>? Visit(IOzFwModule module)
        {
            var index = path.FindIndex(p => string.Equals(p, module.Name, StringComparison.OrdinalIgnoreCase));
            if (index >= 0)
            {
                return [.. path[index..], module.Name];
            }

            if (done.Contains(module.Name))
            {
                return null;
            }

            path.Add(module.Name);
            foreach (var dependency in module.DependsOn.Where(byName.ContainsKey))
            {
                if (Visit(byName[dependency]) is { } cycle)
                {
                    return cycle;
                }
            }

            path.RemoveAt(path.Count - 1);
            done.Add(module.Name);
            return null;
        }

        foreach (var module in modules)
        {
            if (Visit(module) is { } cycle)
            {
                return cycle;
            }
        }

        return null;
    }
}
