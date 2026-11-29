using OzFw.ScribanCodeGen.Model;

namespace OzFw.ScribanCodeGen.Code
{
    /// <summary>Host şablonlarına (<c>t</c>) verilen topoloji görünümü.</summary>
    public sealed class TopologyView
    {
        public required string NamespaceRoot { get; init; }
        public required List<HostView> Hosts { get; init; }

        public static TopologyView From(LoadedTopology loaded)
        {
            var ns = loaded.Topology.NamespaceRoot!;
            var models = loaded.Models.Select(m => m.Model).ToDictionary(m => m.Module, StringComparer.OrdinalIgnoreCase);
            return new TopologyView
            {
                NamespaceRoot = ns,
                Hosts = loaded.Topology.Hosts.Select(h => new HostView
                {
                    Name = h.Name,
                    NamespaceRoot = ns,
                    Port = h.Port!.Value,
                    Modules = h.Modules.Select(name => models[name]).OrderBy(m => m.Module, StringComparer.Ordinal).Select(m => new HostModuleView
                    {
                        Name = m.Module,
                        DisplayName = m.DisplayName ?? m.Module,
                        Namespace = $"{ns}.Modules.{m.Module}",
                        ModuleClass = m.Module + "Module",
                        Project = $@"..\..\Modules\{m.Module}\{ns}.Modules.{m.Module}\{ns}.Modules.{m.Module}.csproj",
                    }).ToList()
                }).ToList()
            };
        }
    }

    /// <summary>Bir host (<c>host</c>): <c>Projects/backend/&lt;Kök&gt;/Hosts/&lt;Kök&gt;.Hosts.&lt;Ad&gt;</c>.</summary>
    public sealed class HostView
    {
        public required string Name { get; init; }
        public required string NamespaceRoot { get; init; }
        public required int Port { get; init; }
        public required List<HostModuleView> Modules { get; init; }
        public string ProjectName => $"{NamespaceRoot}.Hosts.{Name}";
        public string DatabaseName => Naming.ToSnake(NamespaceRoot);
        public string ModuleNames => string.Join(", ", Modules.Select(m => m.Name));
    }

    public sealed class HostModuleView
    {
        public required string Name { get; init; }
        public required string DisplayName { get; init; }
        public required string Namespace { get; init; }
        public required string ModuleClass { get; init; }
        /// <summary>Host projesine göreli modül csproj yolu.</summary>
        public required string Project { get; init; }
    }
}
