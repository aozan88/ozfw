using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using OzFw.Modular;
using OzFw.Modular.Modules;
using OzFw.Modular.Outbox;
using OzFw.Modular.Persistence;
using OzFw.Modular.Security;
using OzFw.Modular.Web;
using USBS.Modules.Stok.Application;
using USBS.Modules.Stok.Contracts;
using USBS.Modules.Stok.Infrastructure;

namespace USBS.Modules.Stok.Tests;

/// <summary>Organizasyon modülünün yerine: bilinen depoları doğrular (modüller arası ref).</summary>
internal sealed class SahteOrganizasyonModulu : IOzFwModule, IExternalReferenceValidator
{
    public static readonly Guid MerkezDepo = Guid.CreateVersion7();

    public string Name => "Organizasyon";

    public string Schema => "organizasyon";

    public bool IsCore => true;

    public void Register(IServiceCollection services, IConfiguration configuration) =>
        services.AddSingleton<IExternalReferenceValidator>(this);

    public bool CanValidate(string module, string entity) => module == "Organizasyon" && entity == "Depo";

    public Task<bool> ExistsAsync(string module, string entity, Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(id == MerkezDepo);
}

internal sealed class InMemoryVeritabani : IModuleDatabaseProvider
{
    private readonly string _ad = Guid.NewGuid().ToString();

    public void Configure(string moduleName, string schema, DbContextOptionsBuilder options) =>
        options.UseInMemoryDatabase($"{_ad}-{moduleName}");
}

internal sealed class DegisirIzinler : IUserPermissionProvider
{
    public HashSet<string> Izinler { get; } = [Permissions.All];

    public Task<IReadOnlySet<string>> GetPermissionsAsync(Guid userId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlySet<string>>(Izinler);
}

internal sealed class OnayDinleyicisi : IIntegrationEventHandler<MalzemeFisiOnaylandi>
{
    public static readonly List<Guid> Gelenler = [];

    public Task HandleAsync(MalzemeFisiOnaylandi integrationEvent, CancellationToken cancellationToken)
    {
        lock (Gelenler)
        {
            Gelenler.Add(integrationEvent.MalzemeFisiId);
        }
        return Task.CompletedTask;
    }
}

/// <summary>Modelden (samples/modular/stok.yaml) üretilmiş Stok modülü gerçek bir host'ta (TestServer).</summary>
public sealed class StokModuleTests : IAsyncLifetime
{
    private const string SecretKey = "test-anahtari-en-az-otuz-iki-karakter-uzunlugunda";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private readonly DegisirIzinler _izinler = new();
    private WebApplication _app = null!;
    private HttpClient _client = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        IOzFwModule[] modules = [new SahteOrganizasyonModulu(), new StokModule()];

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Development" });
        builder.WebHost.UseTestServer();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Jwt:SecretKey"] = SecretKey,
            ["Outbox:Enabled"] = "false", // olaylar testte elle işlenir
        });

        builder.Services.AddSingleton<IModuleDatabaseProvider, InMemoryVeritabani>();
        builder.Services.AddOzFwModularWeb();
        builder.Services.AddOzFwSecurity(builder.Configuration);
        builder.Services.AddOzFwModuleOpenApi(modules);
        builder.AddOzFwModules(modules);
        builder.Services.AddSingleton<IUserPermissionProvider>(_izinler);
        builder.Services.AddIntegrationEventHandler<MalzemeFisiOnaylandi, OnayDinleyicisi>();

        _app = builder.Build();
        _app.UseExceptionHandler();
        _app.UseAuthentication();
        _app.UseAuthorization();
        _app.MapOzFwModules();
        _app.MapOpenApi();

        await _app.InitializeOzFwModulesAsync(Ct);
        await _app.StartAsync(Ct);

        _client = _app.GetTestClient();
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token());
    }

    private static string Token() => new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
    {
        Subject = new ClaimsIdentity([new Claim("sub", Guid.NewGuid().ToString()), new Claim("unique_name", "test")]),
        Issuer = new JwtOptions().Issuer,
        Audience = new JwtOptions().Audience,
        Expires = DateTime.UtcNow.AddMinutes(5),
        SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SecretKey)), SecurityAlgorithms.HmacSha256),
    });

    private async Task<(HttpStatusCode Status, ApiResponse<T>? Body)> Gonder<T>(HttpMethod method, string url, object? body = null)
    {
        using var request = new HttpRequestMessage(method, url);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body, options: Json);
        }

        using var response = await _client.SendAsync(request, Ct);
        var text = await response.Content.ReadAsStringAsync(Ct);
        return (response.StatusCode, text.Length == 0 ? null : JsonSerializer.Deserialize<ApiResponse<T>>(text, Json));
    }

    private async Task<Guid> BirimOlustur(string kod)
    {
        var (status, body) = await Gonder<BirimDto>(HttpMethod.Post, "/api/stok/birimler", new BirimKaydet(kod, kod + " adı", true));
        Assert.Equal(HttpStatusCode.Created, status);
        return body!.Data!.Id;
    }

    private async Task<Guid> KartOlustur(string kod, Guid birimId)
    {
        var (status, body) = await Gonder<StokKartiDto>(HttpMethod.Post, "/api/stok/stok-kartiler", new StokKartiKaydet(kod, kod + " adı", birimId, 20m, null));
        Assert.Equal(HttpStatusCode.Created, status);
        return body!.Data!.Id;
    }

    [Fact]
    public async Task Tanim_crud_tekillik_ve_dogrulama()
    {
        var id = await BirimOlustur("ADET");
        await BirimOlustur("KG");

        var (_, liste) = await Gonder<PagedResult<BirimDto>>(HttpMethod.Get, "/api/stok/birimler?sort=kod&desc=true");
        Assert.Equal(["KG", "ADET"], liste!.Data!.Items.Select(b => b.Kod));
        Assert.Equal(2, liste.Data.TotalCount);

        var (tekrar, hata) = await Gonder<BirimDto>(HttpMethod.Post, "/api/stok/birimler", new BirimKaydet("ADET", "Yine adet", true));
        Assert.Equal(HttpStatusCode.Conflict, tekrar);
        Assert.Contains("Kod", hata!.Message);

        var (gecersiz, alanlar) = await Gonder<BirimDto>(HttpMethod.Post, "/api/stok/birimler", new BirimKaydet("", new string('x', 101), true));
        Assert.Equal(HttpStatusCode.BadRequest, gecersiz);
        Assert.Contains("kod", alanlar!.Errors!.Keys);
        Assert.Contains("ad", alanlar.Errors.Keys);

        var (guncel, birim) = await Gonder<BirimDto>(HttpMethod.Put, $"/api/stok/birimler/{id}", new BirimKaydet("ADET", "Adet", false));
        Assert.Equal(HttpStatusCode.OK, guncel);
        Assert.False(birim!.Data!.Aktif);

        Assert.Equal(HttpStatusCode.OK, (await Gonder<object>(HttpMethod.Delete, $"/api/stok/birimler/{id}")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await Gonder<BirimDto>(HttpMethod.Get, $"/api/stok/birimler/{id}")).Status);

        // Silinen kaydın kodu yeniden kullanılabilir (tekillik silinmemiş kayıtlar arasında)
        await BirimOlustur("ADET");
    }

    [Fact]
    public async Task Yerel_referans_dogrulanir()
    {
        var (status, body) = await Gonder<StokKartiDto>(HttpMethod.Post, "/api/stok/stok-kartiler", new StokKartiKaydet("K1", "Kart", Guid.NewGuid(), 20m, null));

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("Birim bulunamadı.", body!.Message);
    }

    [Fact]
    public async Task Belge_durum_makinesi_satirlar_ve_outbox()
    {
        var birim = await BirimOlustur("ADET");
        var kart1 = await KartOlustur("K1", birim);
        var kart2 = await KartOlustur("K2", birim);
        var depo = SahteOrganizasyonModulu.MerkezDepo;
        var tarih = new DateOnly(2026, 11, 29);

        var (olustu, fis) = await Gonder<MalzemeFisiDto>(HttpMethod.Post, "/api/stok/malzeme-fisleri",
            new MalzemeFisiKaydet(tarih, depo, "ilk", [new(kart1, 5m, birim), new(kart2, 1.5m, birim)]));
        Assert.Equal(HttpStatusCode.Created, olustu);
        var id = fis!.Data!.Id;
        Assert.Equal(MalzemeFisiDurumu.Taslak, fis.Data.Durum);
        Assert.Equal([1, 2], fis.Data.Satirlar.Select(s => s.Sira));

        var (guncel, tekSatir) = await Gonder<MalzemeFisiDto>(HttpMethod.Put, $"/api/stok/malzeme-fisleri/{id}",
            new MalzemeFisiKaydet(tarih, depo, "düzeltildi", [new(kart2, 3m, birim)]));
        Assert.Equal(HttpStatusCode.OK, guncel);
        Assert.Equal(3m, Assert.Single(tekSatir!.Data!.Satirlar).Miktar);

        var (onay, onayli) = await Gonder<MalzemeFisiDto>(HttpMethod.Post, $"/api/stok/malzeme-fisleri/{id}/onayla");
        Assert.Equal(HttpStatusCode.OK, onay);
        Assert.Equal(MalzemeFisiDurumu.Onayli, onayli!.Data!.Durum);

        Assert.Equal(HttpStatusCode.Conflict, (await Gonder<MalzemeFisiDto>(HttpMethod.Post, $"/api/stok/malzeme-fisleri/{id}/onayla")).Status);
        Assert.Equal(HttpStatusCode.Conflict, (await Gonder<MalzemeFisiDto>(HttpMethod.Put, $"/api/stok/malzeme-fisleri/{id}",
            new MalzemeFisiKaydet(tarih, depo, null, [new(kart1, 1m, birim)]))).Status);

        var (iptal, iptalEdildi) = await Gonder<MalzemeFisiDto>(HttpMethod.Post, $"/api/stok/malzeme-fisleri/{id}/iptal");
        Assert.Equal(HttpStatusCode.OK, iptal);
        Assert.Equal(MalzemeFisiDurumu.Iptal, iptalEdildi!.Data!.Durum);
        Assert.Equal(HttpStatusCode.Conflict, (await Gonder<object>(HttpMethod.Delete, $"/api/stok/malzeme-fisleri/{id}")).Status);

        // Olaylar komutla aynı kayıt işleminde outbox'a yazıldı; işleyici tüketiciye iletir
        using (var scope = _app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<StokDbContext>();
            var tipler = await db.OutboxMessages.Select(m => m.Type).ToListAsync(Ct);
            Assert.Contains(tipler, t => t.Contains(nameof(MalzemeFisiOnaylandi)));
            Assert.Contains(tipler, t => t.Contains(nameof(MalzemeFisiIptalEdildi)));
        }

        await _app.Services.GetRequiredService<OutboxProcessor<StokDbContext>>().ProcessBatchAsync(Ct);
        lock (OnayDinleyicisi.Gelenler)
        {
            Assert.Contains(id, OnayDinleyicisi.Gelenler);
        }
    }

    [Fact]
    public async Task Belge_satir_ve_modul_disi_referanslari_dogrulanir()
    {
        var birim = await BirimOlustur("ADET");
        var kart = await KartOlustur("K1", birim);

        var (bilinmeyenDepo, depoHatasi) = await Gonder<MalzemeFisiDto>(HttpMethod.Post, "/api/stok/malzeme-fisleri",
            new MalzemeFisiKaydet(new DateOnly(2026, 11, 29), Guid.NewGuid(), null, [new(kart, 1m, birim)]));
        Assert.Equal(HttpStatusCode.BadRequest, bilinmeyenDepo);
        Assert.Equal("Organizasyon.Depo bulunamadı.", depoHatasi!.Message);

        var (bilinmeyenKart, _) = await Gonder<MalzemeFisiDto>(HttpMethod.Post, "/api/stok/malzeme-fisleri",
            new MalzemeFisiKaydet(new DateOnly(2026, 11, 29), SahteOrganizasyonModulu.MerkezDepo, null, [new(Guid.NewGuid(), 1m, birim)]));
        Assert.Equal(HttpStatusCode.BadRequest, bilinmeyenKart);

        var (satirsiz, satirHatasi) = await Gonder<MalzemeFisiDto>(HttpMethod.Post, "/api/stok/malzeme-fisleri",
            new MalzemeFisiKaydet(new DateOnly(2026, 11, 29), SahteOrganizasyonModulu.MerkezDepo, null, []));
        Assert.Equal(HttpStatusCode.BadRequest, satirsiz);
        Assert.Contains("satirlar", satirHatasi!.Errors!.Keys);
    }

    [Fact]
    public async Task Defter_yalnizca_eklenir()
    {
        var birim = await BirimOlustur("ADET");
        var kart = await KartOlustur("K1", birim);

        var (eklendi, hareket) = await Gonder<StokHareketDto>(HttpMethod.Post, "/api/stok/hareketler",
            new StokHareketKaydet(new DateOnly(2026, 11, 29), kart, SahteOrganizasyonModulu.MerkezDepo, 10m, null, "devir"));
        Assert.Equal(HttpStatusCode.Created, eklendi);

        var id = hareket!.Data!.Id;
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await Gonder<object>(HttpMethod.Delete, $"/api/stok/hareketler/{id}")).Status);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await Gonder<object>(HttpMethod.Put, $"/api/stok/hareketler/{id}",
            new StokHareketKaydet(new DateOnly(2026, 11, 29), kart, SahteOrganizasyonModulu.MerkezDepo, 1m, null, null))).Status);
    }

    [Fact]
    public async Task Komut_izni_ayri_denetlenir()
    {
        _izinler.Izinler.Clear();
        _izinler.Izinler.UnionWith([StokPermissions.TanimOkuma, StokPermissions.TanimYazma, StokPermissions.FisOkuma, StokPermissions.FisYazma]);

        var birim = await BirimOlustur("ADET");
        var kart = await KartOlustur("K1", birim);
        var (_, fis) = await Gonder<MalzemeFisiDto>(HttpMethod.Post, "/api/stok/malzeme-fisleri",
            new MalzemeFisiKaydet(new DateOnly(2026, 11, 29), SahteOrganizasyonModulu.MerkezDepo, null, [new(kart, 1m, birim)]));

        Assert.Equal(HttpStatusCode.Forbidden, (await Gonder<object>(HttpMethod.Post, $"/api/stok/malzeme-fisleri/{fis!.Data!.Id}/onayla")).Status);
        Assert.Equal("stok.fis.onay", StokPermissions.FisOnay);
    }

    [Fact]
    public async Task Modul_openapi_dokumani_uretilen_uclari_icerir()
    {
        var json = await _client.GetStringAsync("/openapi/stok.json", Ct);

        Assert.Contains("\"/api/stok/birimler/{id}\"", json);
        Assert.Contains("\"/api/stok/malzeme-fisleri/{id}/onayla\"", json);
        Assert.Contains("Stok Yönetimi API", json);
    }

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _app.DisposeAsync();
    }
}
