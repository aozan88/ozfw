using OzFw.ScribanCodeGen.Model;

namespace OzFw.ScribanCodeGen.Code
{
    /// <summary>Host şablonlarına (<c>t</c>) verilen topoloji görünümü.</summary>
    public sealed class TopologyView
    {
        public required string NamespaceRoot { get; init; }
        public required List<HostView> Hosts { get; init; }
        public required string Transport { get; init; }
        public bool UsesRabbitMq => Transport == Transports.RabbitMq;
        /// <summary>Birden çok host'un önündeki gateway (yoksa null).</summary>
        public GatewayView? Gateway { get; init; }
        public bool HasGateway => Gateway != null;
        /// <summary>Başka host'tan çağrılan modüllerin Contracts HTTP istemcileri.</summary>
        public required List<ClientView> Clients { get; init; }
        public string DatabaseName => Naming.ToSnake(NamespaceRoot);
        public string ComposeName => Naming.ToKebab(NamespaceRoot);

        public static TopologyView From(LoadedTopology loaded)
        {
            var topology = loaded.Topology;
            var ns = topology.NamespaceRoot!;
            var models = loaded.Models.Select(m => m.Model).ToDictionary(m => m.Module, StringComparer.OrdinalIgnoreCase);
            var hostOf = topology.Hosts.SelectMany(h => h.Modules.Select(m => (Module: m, Host: h))).ToDictionary(x => x.Module, x => x.Host, StringComparer.OrdinalIgnoreCase);
            HostModuleView Module(CodeGenModel m) => new()
            {
                Name = m.Module,
                Kebab = Naming.ToKebab(m.Module),
                DisplayName = m.DisplayName ?? m.Module,
                Namespace = $"{ns}.Modules.{m.Module}",
                ModuleClass = m.Module + "Module",
                Project = $@"..\..\Modules\{m.Module}\{ns}.Modules.{m.Module}\{ns}.Modules.{m.Module}.csproj",
                ClientProject = $@"..\..\Modules\{m.Module}\{ns}.Modules.{m.Module}.Client\{ns}.Modules.{m.Module}.Client.csproj",
            };

            var hosts = topology.Hosts.Select(h =>
            {
                var own = h.Modules.Select(name => models[name]).OrderBy(m => m.Module, StringComparer.Ordinal).ToList();
                // Başka host'taki bağımlılıklar: istemci + adres
                var remotes = own.SelectMany(m => m.DependsOn ?? new())
                    .Where(d => hostOf.TryGetValue(d, out var other) && other != h)
                    .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal)
                    .Select(d => new RemoteView { Module = Module(models[d]), Url = $"http://localhost:{hostOf[d].Port}/", Host = hostOf[d].Name })
                    .ToList();
                return new HostView
                {
                    Name = h.Name,
                    NamespaceRoot = ns,
                    Port = h.Port!.Value,
                    Modules = own.Select(Module).ToList(),
                    Remotes = remotes,
                    UsesRabbitMq = topology.Transport == Transports.RabbitMq,
                };
            }).ToList();

            var clients = hosts.SelectMany(h => h.Remotes).Select(r => r.Module.Name).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)
                .Select(name => new ClientView { Module = ModuleView.From(models[name], CSharpLayerGenerator.DefaultApiPort), NamespaceRoot = ns })
                .ToList();

            return new TopologyView
            {
                NamespaceRoot = ns,
                Hosts = hosts,
                Transport = topology.Transport ?? Transports.InProcess,
                Clients = clients,
                Gateway = topology.GatewayPort is { } port ? new GatewayView { Port = port, NamespaceRoot = ns, Hosts = hosts } : null,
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
        /// <summary>Bu host'taki modüllerin başka host'ta çalışan bağımlılıkları.</summary>
        public List<RemoteView> Remotes { get; init; } = new();
        public bool HasRemotes => Remotes.Count > 0;
        public bool UsesRabbitMq { get; init; }
        public bool HasTopologyServices => HasRemotes || UsesRabbitMq;
        public string ProjectName => $"{NamespaceRoot}.Hosts.{Name}";
        public string Kebab => Naming.ToKebab(Name);
        public string DatabaseName => Naming.ToSnake(NamespaceRoot);
        public string ModuleNames => string.Join(", ", Modules.Select(m => m.Name));
    }

    public sealed class HostModuleView
    {
        public required string Name { get; init; }
        public required string Kebab { get; init; }
        public required string DisplayName { get; init; }
        public required string Namespace { get; init; }
        public required string ModuleClass { get; init; }
        /// <summary>Host projesine göreli modül csproj yolu.</summary>
        public required string Project { get; init; }
        /// <summary>Host projesine göreli istemci (Contracts HTTP) csproj yolu.</summary>
        public required string ClientProject { get; init; }
        /// <summary>Modülün OpenAPI doküman adı (/openapi/&lt;ad&gt;.json).</summary>
        public string OpenApiName => Name.ToLowerInvariant();
    }

    /// <summary>Başka host'taki bağımlılık: <c>Servisler:&lt;Modül&gt;</c> adresi ve istemcisi.</summary>
    public sealed class RemoteView
    {
        public required HostModuleView Module { get; init; }
        public required string Url { get; init; }
        public required string Host { get; init; }
        public string HostKebab => Naming.ToKebab(Host);
    }

    /// <summary>Contracts HTTP istemcisi (<c>c</c>): <c>&lt;Kök&gt;.Modules.&lt;M&gt;.Client</c>.</summary>
    public sealed class ClientView
    {
        public required ModuleView Module { get; init; }
        public required string NamespaceRoot { get; init; }
        public string Name => Module.Name;
        public string Namespace => $"{NamespaceRoot}.Modules.{Name}.Client";
        public string ContractsNamespace => $"{NamespaceRoot}.Modules.{Name}.Contracts";
        public string ProjectName => Namespace;
        public string Dir => $"Projects/backend/{NamespaceRoot}/Modules/{Name}/{Namespace}";
        public string EntityNames => string.Join(" or ", Module.Entities.Select(e => $"\"{e.Name}\""));
    }

    /// <summary>YARP gateway: modül önekleri → host'lar.</summary>
    public sealed class GatewayView
    {
        public required int Port { get; init; }
        public required string NamespaceRoot { get; init; }
        public required List<HostView> Hosts { get; init; }
        public string ProjectName => $"{NamespaceRoot}.Gateway";
        public string Kebab => "gateway";
        /// <summary>Oturum açma (/api/auth, /api/dev) uçlarını karşılayan host.</summary>
        public HostView AuthHost => Hosts[0];
    }
}
