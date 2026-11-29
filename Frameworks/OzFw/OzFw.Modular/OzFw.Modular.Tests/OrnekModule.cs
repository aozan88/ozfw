using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OzFw.Modular;
using OzFw.Modular.Modules;
using OzFw.Modular.Security;
using OzFw.Modular.Web;

namespace OzFwTest.Modules.Ornek
{
    /// <summary>Üretilecek bir modülün en küçük hâli: internal controller, minimal uç, izinler.</summary>
    public sealed class OrnekModule : IOzFwModule
    {
        public const string UrunOku = "ornek.urun.oku";
        public const string UrunSil = "ornek.urun.sil";

        public string Name => "Ornek";
        public string Schema => "ornek";
        public string? RoutePrefix => "api/ornek";

        public void Register(IServiceCollection services, IConfiguration configuration)
        {
            services.AddScoped<IUserPermissionProvider, SabitIzinler>();
            services.AddPermissionDefinitions(
            [
                new PermissionDefinition(UrunOku, Name, "Ürünleri görüntüle"),
                new PermissionDefinition(UrunSil, Name, "Ürün sil"),
            ]);
        }

        public void MapEndpoints(IEndpointRouteBuilder endpoints) =>
            endpoints.MapGet("/ping", () => Results.Ok(ApiResponse.Ok("pong")));
    }

    /// <summary>Kimlik modülünün yerine: her kullanıcıya yalnızca okuma izni verir.</summary>
    internal sealed class SabitIzinler : IUserPermissionProvider
    {
        public Task<IReadOnlySet<string>> GetPermissionsAsync(Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlySet<string>>(new HashSet<string> { OrnekModule.UrunOku });
    }

    [ApiController]
    [Route("urunler")]
    internal sealed class UrunlerController : ControllerBase
    {
        [HttpGet]
        public ActionResult<ApiResponse<string[]>> Liste() => Ok(ApiResponse.Ok(new[] { "U-1", "U-2" }));
    }

    [Route("gizli")]
    internal sealed class GizliController : ApiControllerBase
    {
        [HttpGet]
        [HasPermission(OrnekModule.UrunOku)]
        public ActionResult<ApiResponse<string>> Oku() => OkResponse("gizli veri");

        [HttpDelete("{id:guid}")]
        [HasPermission(OrnekModule.UrunSil)]
        public ActionResult<ApiResponse<object>> Sil(Guid id) => FromResult(Result.Success());

        [HttpGet("{id:guid}")]
        [HasPermission(OrnekModule.UrunOku)]
        public ActionResult<ApiResponse<string>> Getir(Guid id) =>
            FromResult(Result<string>.Failure(Error.NotFound("urun.yok", "Ürün bulunamadı.")));
    }
}

namespace OzFwTest.Modules.Ornek.Domain
{
    /// <summary>Kurallara uyan domain tipi: yalnızca OzFw.Modular.Abstractions'a bağlı.</summary>
    public sealed class Kategori(string ad) : Entity
    {
        public string Ad { get; } = ad;
    }
}

namespace OzFwTest.Modules.Ornek.Application
{
    /// <summary>Kuralı çiğneyen tip: başka modülün domain'ine doğrudan erişiyor.</summary>
    internal static class SizintiYapan
    {
        public static string Oku(OzFwTest.Modules.Bozuk.Domain.BozukVarlik varlik) => varlik.ToString()!;
    }
}

namespace OzFwTest.Modules.Bozuk.Domain
{
    /// <summary>Kuralı çiğneyen domain tipi: EF Core'a bağlı.</summary>
    public sealed class BozukVarlik : Entity
    {
        public DbContext? Context { get; set; }
    }
}
