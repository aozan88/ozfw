using System.Reflection;

namespace OzFw.ScribanCodeGen.Code
{
    /// <summary>Üretilen projelerin OzFW kütüphanelerine (OzFw.Modular.*) nasıl bağlanacağı.</summary>
    public enum FrameworkReference
    {
        /// <summary>OzFW reposunun içinde: Frameworks/OzFw/OzFw.Modular'a göreli ProjectReference.</summary>
        Project,

        /// <summary>Başka bir çözümde: NuGet paketi (PackageReference; sürüm merkezi paket yönetiminden).</summary>
        Package,
    }

    /// <summary>Aracın sürümü ve derlendiği Directory.Packages.props'taki paket sürümleri (derlemeye gömülü).</summary>
    public static class ToolInfo
    {
        private static readonly AssemblyMetadataAttribute[] Metadata =
            typeof(ToolInfo).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().ToArray();

        /// <summary>OzFW paketlerinin sürümü (OzFw.Tool, OzFw.Modular.*).</summary>
        public static string Version { get; } = Metadata.FirstOrDefault(m => m.Key == "OzFwVersion")?.Value ?? "0.0.0";

        /// <summary>Paket kimliği → sürüm; OzFw.Modular.* aracın kendi sürümüdür.</summary>
        public static IReadOnlyDictionary<string, string> PackageVersions { get; } = BuildVersions();

        /// <summary>OzFW kütüphaneleri repo içinde mi: &lt;root&gt;/Frameworks/OzFw/OzFw.Modular/OzFw.Modular/OzFw.Modular.csproj.</summary>
        public static FrameworkReference Detect(string root) =>
            File.Exists(Path.Combine(root, "Frameworks", "OzFw", "OzFw.Modular", "OzFw.Modular", "OzFw.Modular.csproj"))
                ? FrameworkReference.Project
                : FrameworkReference.Package;

        private static Dictionary<string, string> BuildVersions()
        {
            var versions = Metadata
                .Where(m => m.Key.StartsWith("PackageVersion:", StringComparison.Ordinal) && m.Value != null)
                .ToDictionary(m => m.Key["PackageVersion:".Length..], m => m.Value!, StringComparer.OrdinalIgnoreCase);
            foreach (var package in new[] { "OzFw.Modular", "OzFw.Modular.Abstractions", "OzFw.Modular.Testing", "OzFw.Modular.RabbitMq" })
                versions[package] = Version;
            return versions;
        }
    }
}
