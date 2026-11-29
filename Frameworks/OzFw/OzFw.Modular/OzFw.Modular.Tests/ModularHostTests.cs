using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using OzFw.Modular.Modules;
using OzFw.Modular.Security;
using OzFw.Modular.Web;
using OzFwTest.Modules.Ornek;

namespace OzFw.Modular.Tests;

internal sealed class DegistirilebilirModulDurumu : IModuleStateProvider
{
    public HashSet<string> Kapali { get; } = new(StringComparer.OrdinalIgnoreCase);

    public bool IsEnabled(string moduleName) => !Kapali.Contains(moduleName);
}

/// <summary>Modülü gerçek bir ASP.NET Core host'unda (TestServer) çalıştırır.</summary>
public sealed class ModularHostTests : IAsyncLifetime
{
    private const string SecretKey = "test-anahtari-en-az-otuz-iki-karakter-uzunlugunda";

    private readonly DegistirilebilirModulDurumu _durum = new();
    private WebApplication _app = null!;
    private HttpClient _client = null!;

    public async ValueTask InitializeAsync()
    {
        IOzFwModule[] modules = [new OrnekModule()];

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Development" });
        builder.WebHost.UseTestServer();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["Jwt:SecretKey"] = SecretKey });

        builder.Services.AddSingleton<IModuleStateProvider>(_durum);
        builder.Services.AddOzFwModularWeb();
        builder.Services.AddOzFwSecurity(builder.Configuration);
        builder.Services.AddOzFwModuleOpenApi(modules);
        builder.AddOzFwModules(modules);

        _app = builder.Build();
        _app.UseExceptionHandler();
        _app.UseAuthentication();
        _app.UseAuthorization();
        _app.MapOzFwModules();
        _app.MapOpenApi();
        _app.MapGet("/modul-disi", () => "x");

        await _app.InitializeOzFwModulesAsync(TestContext.Current.CancellationToken);
        await _app.StartAsync(TestContext.Current.CancellationToken);
        _client = _app.GetTestClient();
    }

    private static string Token(Guid userId) => new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
    {
        Subject = new ClaimsIdentity([new Claim("sub", userId.ToString()), new Claim("unique_name", "test")]),
        Issuer = new JwtOptions().Issuer,
        Audience = new JwtOptions().Audience,
        Expires = DateTime.UtcNow.AddMinutes(5),
        SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SecretKey)), SecurityAlgorithms.HmacSha256),
    });

    private async Task<HttpResponseMessage> Gonder(HttpMethod method, string url, bool yetkili = false)
    {
        using var request = new HttpRequestMessage(method, url);
        if (yetkili)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token(Guid.NewGuid()));
        }

        return await _client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Internal_controller_ve_minimal_uc_modul_onekiyle_yayinlanir()
    {
        var urunler = await _client.GetFromJsonAsync<ApiResponse<string[]>>("/api/ornek/urunler", TestContext.Current.CancellationToken);
        Assert.Equal(["U-1", "U-2"], urunler!.Data!);

        var ping = await _client.GetFromJsonAsync<ApiResponse<string>>("/api/ornek/ping", TestContext.Current.CancellationToken);
        Assert.Equal("pong", ping!.Data);

        Assert.Equal(HttpStatusCode.NotFound, (await Gonder(HttpMethod.Get, "/urunler")).StatusCode);
    }

    [Fact]
    public async Task Kapali_modulun_tum_uclari_404_doner()
    {
        _durum.Kapali.Add("Ornek");

        foreach (var url in new[] { "/api/ornek/urunler", "/api/ornek/ping" })
        {
            var response = await Gonder(HttpMethod.Get, url);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            var body = await response.Content.ReadFromJsonAsync<ApiResponse<object>>(TestContext.Current.CancellationToken);
            Assert.False(body!.Success);
            Assert.Contains("modülü kapalı", body.Message);
        }
    }

    [Fact]
    public async Task Izinler_jwt_ve_izin_saglayicisiyla_denetlenir()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await Gonder(HttpMethod.Get, "/api/ornek/gizli")).StatusCode);

        var oku = await Gonder(HttpMethod.Get, "/api/ornek/gizli", yetkili: true);
        Assert.Equal(HttpStatusCode.OK, oku.StatusCode);

        Assert.Equal(HttpStatusCode.Forbidden, (await Gonder(HttpMethod.Delete, $"/api/ornek/gizli/{Guid.NewGuid()}", yetkili: true)).StatusCode);
    }

    [Fact]
    public async Task Basarisiz_sonuc_zarfla_ve_dogru_durum_koduyla_doner()
    {
        var response = await Gonder(HttpMethod.Get, $"/api/ornek/gizli/{Guid.NewGuid()}", yetkili: true);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<ApiResponse<string>>(TestContext.Current.CancellationToken);
        Assert.False(body!.Success);
        Assert.Equal("Ürün bulunamadı.", body.Message);
    }

    [Fact]
    public async Task Modul_basina_openapi_dokumani_yalnizca_modulun_uclarini_icerir()
    {
        var json = await _client.GetStringAsync("/openapi/ornek.json", TestContext.Current.CancellationToken);

        Assert.Contains("\"/api/ornek/urunler\"", json);
        Assert.Contains("\"/api/ornek/ping\"", json);
        Assert.Contains("\"/api/ornek/gizli\"", json);
        Assert.DoesNotContain("modul-disi", json);
        Assert.Contains("Ornek API", json);
    }

    [Fact]
    public void Izin_tanimlari_ve_modul_bilgisi_kayitlidir()
    {
        var permissions = _app.Services.GetServices<PermissionDefinition>().Select(p => p.Code);
        Assert.Equal([OrnekModule.UrunOku, OrnekModule.UrunSil], permissions);

        var info = _app.Services.GetRequiredService<ModuleRegistry>().Find("ornek");
        Assert.Equal("ornek", info!.Schema);
    }

    [Fact]
    public void Gecersiz_topoloji_host_kurulurken_reddedilir()
    {
        var builder = WebApplication.CreateBuilder();
        IOzFwModule[] modules = [new FakeModule("Satis", typeof(object).Assembly, dependsOn: "Stok")];

        var ex = Assert.Throws<ModuleTopologyException>(() => builder.AddOzFwModules(modules));
        Assert.Contains("'Stok' bu host'ta yok", Assert.Single(ex.Problems));
    }

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _app.DisposeAsync();
    }
}
