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
using USBS.Modules.Organizasyon;
using USBS.Modules.Stok.Application;
using USBS.Modules.Stok.Application.Handlers;
using USBS.Modules.Stok.Contracts;
using USBS.Modules.Stok.Infrastructure;
using OrgApp = USBS.Modules.Organizasyon.Application;

namespace USBS.Modules.Stok.Tests;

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

/// <summary>
/// Modelden (samples/modular/stok.yaml, organizasyon.yaml) üretilmiş iki modül aynı host'ta (TestServer + EF InMemory).
/// Stok'taki ref(Organizasyon.Depo) alanları Organizasyon'un üretilmiş doğrulayıcısıyla denetlenir.
/// </summary>
public sealed class StokModuleTests : IAsyncLifetime
{
    private const string SecretKey = "test-anahtari-en-az-otuz-iki-karakter-uzunlugunda";
    private static readonly DateOnly Tarih = new(2026, 11, 29);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private readonly DegisirIzinler _izinler = new();
    private WebApplication _app = null!;
    private HttpClient _client = null!;
    private Guid _depo;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        IOzFwModule[] modules = [new OrganizasyonModule(), new StokModule()];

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

        var (status, depo) = await Gonder<OrgApp.DepoDto>(HttpMethod.Post, "/api/organizasyon/depolar", new OrgApp.DepoKaydet("MERKEZ", "Merkez depo", true));
        Assert.Equal(HttpStatusCode.Created, status);
        _depo = depo!.Data!.Id;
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

    private async Task<MalzemeFisiDto> FisOlustur(params MalzemeFisiSatiriKaydet[] satirlar)
    {
        var (status, fis) = await Gonder<MalzemeFisiDto>(HttpMethod.Post, "/api/stok/malzeme-fisleri", new MalzemeFisiKaydet(Tarih, _depo, null, satirlar));
        Assert.Equal(HttpStatusCode.Created, status);
        return fis!.Data!;
    }

    private Task<int> OutboxIsle() => _app.Services.GetRequiredService<OutboxProcessor<StokDbContext>>().ProcessBatchAsync(Ct);

    [Fact]
    public async Task Liste_arama_referans_evet_hayir_tarih_ve_durum_filtreleri()
    {
        var adet = await BirimOlustur("ADET");
        var kg = await BirimOlustur("KG");
        await Gonder<BirimDto>(HttpMethod.Put, $"/api/stok/birimler/{kg}", new BirimKaydet("KG", "Kilogram", false));
        var vida = await KartOlustur("VIDA", adet);
        await KartOlustur("SOMUN", adet);
        await KartOlustur("UN", kg);

        async Task<List<string>> Kodlar<T>(string url, Func<T, string> kod) =>
            (await Gonder<PagedResult<T>>(HttpMethod.Get, url)).Body!.Data!.Items.Select(kod).Order().ToList();

        Assert.Equal(["KG"], await Kodlar<BirimDto>("/api/stok/birimler?ara=kilo", b => b.Kod));     // ad'da, büyük/küçük harf duyarsız
        Assert.Equal(["ADET"], await Kodlar<BirimDto>("/api/stok/birimler?aktif=true", b => b.Kod));
        Assert.Equal(["SOMUN", "VIDA"], await Kodlar<StokKartiDto>($"/api/stok/stok-kartiler?birimId={adet}", k => k.Kod));
        Assert.Equal(["VIDA"], await Kodlar<StokKartiDto>($"/api/stok/stok-kartiler?birimId={adet}&ara=vi", k => k.Kod));

        var taslak = await FisOlustur(new MalzemeFisiSatiriKaydet(vida, 1m, adet));
        var onayli = await FisOlustur(new MalzemeFisiSatiriKaydet(vida, 2m, adet));
        Assert.Equal(HttpStatusCode.OK, (await Gonder<MalzemeFisiDto>(HttpMethod.Post, $"/api/stok/malzeme-fisleri/{onayli.Id}/onayla")).Status);

        Assert.Equal([onayli.Numara], await Kodlar<MalzemeFisiListeDto>("/api/stok/malzeme-fisleri?durum=Onayli", f => f.Numara));
        Assert.Equal([taslak.Numara], await Kodlar<MalzemeFisiListeDto>($"/api/stok/malzeme-fisleri?ara={taslak.Numara[^3..]}", f => f.Numara));   // numarada arama
        Assert.Equal(2, (await Kodlar<MalzemeFisiListeDto>($"/api/stok/malzeme-fisleri?tarihBaslangic={Tarih:yyyy-MM-dd}&tarihBitis={Tarih:yyyy-MM-dd}&depoId={_depo}", f => f.Numara)).Count);
        Assert.Empty(await Kodlar<MalzemeFisiListeDto>($"/api/stok/malzeme-fisleri?tarihBaslangic={Tarih.AddDays(1):yyyy-MM-dd}", f => f.Numara));
    }

    private async Task<decimal> Bakiye(Guid kart)
    {
        using var scope = _app.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IStokSorgulari>().StokBakiyesiAsync(kart, _depo, Ct);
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
    public async Task Belge_durum_makinesi_numara_satirlar_ve_outbox()
    {
        var birim = await BirimOlustur("ADET");
        var kart1 = await KartOlustur("K1", birim);
        var kart2 = await KartOlustur("K2", birim);

        var fis = await FisOlustur(new MalzemeFisiSatiriKaydet(kart1, 5m, birim), new(kart2, 1.5m, birim));
        var id = fis.Id;
        Assert.Equal("MF2026000001", fis.Numara);
        Assert.Equal(MalzemeFisiDurumu.Taslak, fis.Durum);
        Assert.Equal([1, 2], fis.Satirlar.Select(s => s.Sira));
        Assert.Equal("MF2026000002", (await FisOlustur(new MalzemeFisiSatiriKaydet(kart1, 1m, birim))).Numara);

        var (guncel, tekSatir) = await Gonder<MalzemeFisiDto>(HttpMethod.Put, $"/api/stok/malzeme-fisleri/{id}",
            new MalzemeFisiKaydet(Tarih, _depo, "düzeltildi", [new(kart2, 3m, birim)]));
        Assert.Equal(HttpStatusCode.OK, guncel);
        Assert.Equal(3m, Assert.Single(tekSatir!.Data!.Satirlar).Miktar);
        Assert.Equal("MF2026000001", tekSatir.Data.Numara);

        var (onay, onayli) = await Gonder<MalzemeFisiDto>(HttpMethod.Post, $"/api/stok/malzeme-fisleri/{id}/onayla");
        Assert.Equal(HttpStatusCode.OK, onay);
        Assert.Equal(MalzemeFisiDurumu.Onayli, onayli!.Data!.Durum);

        Assert.Equal(HttpStatusCode.Conflict, (await Gonder<MalzemeFisiDto>(HttpMethod.Post, $"/api/stok/malzeme-fisleri/{id}/onayla")).Status);
        Assert.Equal(HttpStatusCode.Conflict, (await Gonder<MalzemeFisiDto>(HttpMethod.Put, $"/api/stok/malzeme-fisleri/{id}",
            new MalzemeFisiKaydet(Tarih, _depo, null, [new(kart1, 1m, birim)]))).Status);

        var (iptal, iptalEdildi) = await Gonder<MalzemeFisiDto>(HttpMethod.Post, $"/api/stok/malzeme-fisleri/{id}/iptal");
        Assert.Equal(HttpStatusCode.OK, iptal);
        Assert.Equal(MalzemeFisiDurumu.Iptal, iptalEdildi!.Data!.Durum);
        Assert.Equal(HttpStatusCode.Conflict, (await Gonder<object>(HttpMethod.Delete, $"/api/stok/malzeme-fisleri/{id}")).Status);

        using (var scope = _app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<StokDbContext>();
            var tipler = await db.OutboxMessages.Select(m => m.Type).ToListAsync(Ct);
            Assert.Contains(tipler, t => t.Contains(nameof(MalzemeFisiOnaylandi)));
            Assert.Contains(tipler, t => t.Contains(nameof(MalzemeFisiIptalEdildi)));
        }

        await OutboxIsle();
        lock (OnayDinleyicisi.Gelenler)
        {
            Assert.Contains(id, OnayDinleyicisi.Gelenler);
        }
    }

    [Fact]
    public async Task Onay_olayi_hareket_ve_bakiye_yazar_iptal_ters_kayitla_geri_alir()
    {
        var birim = await BirimOlustur("ADET");
        var kart1 = await KartOlustur("K1", birim);
        var kart2 = await KartOlustur("K2", birim);
        var fis = await FisOlustur(new MalzemeFisiSatiriKaydet(kart1, 5m, birim), new(kart2, 2m, birim), new(kart1, 1m, birim));

        await Gonder<MalzemeFisiDto>(HttpMethod.Post, $"/api/stok/malzeme-fisleri/{fis.Id}/onayla");
        Assert.Equal(0m, await Bakiye(kart1)); // olay henüz işlenmedi (outbox)

        await OutboxIsle();
        Assert.Equal(6m, await Bakiye(kart1));
        Assert.Equal(2m, await Bakiye(kart2));

        var (_, hareketler) = await Gonder<PagedResult<StokHareketDto>>(HttpMethod.Get, "/api/stok/hareketler?pageSize=50");
        Assert.Equal(3, hareketler!.Data!.TotalCount);
        Assert.All(hareketler.Data.Items, h => Assert.Equal(fis.Id, h.KaynakBelgeId));

        var (_, bakiyeler) = await Gonder<PagedResult<StokBakiyeDto>>(HttpMethod.Get, $"/api/stok/stok-bakiyeler?stokKartiId={kart1}");
        Assert.Equal(6m, Assert.Single(bakiyeler!.Data!.Items).Miktar);

        await Gonder<MalzemeFisiDto>(HttpMethod.Post, $"/api/stok/malzeme-fisleri/{fis.Id}/iptal");
        await OutboxIsle();
        Assert.Equal(0m, await Bakiye(kart1));
        Assert.Equal(0m, await Bakiye(kart2));

        var (_, sonra) = await Gonder<PagedResult<StokHareketDto>>(HttpMethod.Get, "/api/stok/hareketler?pageSize=50");
        Assert.Equal(6, sonra!.Data!.TotalCount);
        Assert.Equal(3, sonra.Data.Items.Count(h => h.TersKaydiId != null));
    }

    [Fact]
    public async Task Olay_isleyicisi_ayni_olayi_iki_kez_islemez()
    {
        var birim = await BirimOlustur("ADET");
        var kart = await KartOlustur("K1", birim);
        var fis = await FisOlustur(new MalzemeFisiSatiriKaydet(kart, 4m, birim));
        await Gonder<MalzemeFisiDto>(HttpMethod.Post, $"/api/stok/malzeme-fisleri/{fis.Id}/onayla");

        var olay = new MalzemeFisiOnaylandi(fis.Id);
        for (var i = 0; i < 2; i++)
        {
            using var scope = _app.Services.CreateScope();
            var isleyici = ActivatorUtilities.CreateInstance<FisOnayHareketleri>(scope.ServiceProvider);
            await isleyici.HandleAsync(olay, Ct);
        }

        Assert.Equal(4m, await Bakiye(kart));
    }

    [Fact]
    public async Task Belge_satir_ve_modul_disi_referanslari_dogrulanir()
    {
        var birim = await BirimOlustur("ADET");
        var kart = await KartOlustur("K1", birim);

        var (bilinmeyenDepo, depoHatasi) = await Gonder<MalzemeFisiDto>(HttpMethod.Post, "/api/stok/malzeme-fisleri",
            new MalzemeFisiKaydet(Tarih, Guid.NewGuid(), null, [new(kart, 1m, birim)]));
        Assert.Equal(HttpStatusCode.BadRequest, bilinmeyenDepo);
        Assert.Equal("Organizasyon.Depo bulunamadı.", depoHatasi!.Message);

        var (bilinmeyenKart, _) = await Gonder<MalzemeFisiDto>(HttpMethod.Post, "/api/stok/malzeme-fisleri",
            new MalzemeFisiKaydet(Tarih, _depo, null, [new(Guid.NewGuid(), 1m, birim)]));
        Assert.Equal(HttpStatusCode.BadRequest, bilinmeyenKart);

        var (satirsiz, satirHatasi) = await Gonder<MalzemeFisiDto>(HttpMethod.Post, "/api/stok/malzeme-fisleri",
            new MalzemeFisiKaydet(Tarih, _depo, null, []));
        Assert.Equal(HttpStatusCode.BadRequest, satirsiz);
        Assert.Contains("satirlar", satirHatasi!.Errors!.Keys);
    }

    [Fact]
    public async Task Defter_yalnizca_eklenir_ve_ters_kayitla_duzeltilir()
    {
        var birim = await BirimOlustur("ADET");
        var kart = await KartOlustur("K1", birim);

        var (eklendi, hareket) = await Gonder<StokHareketDto>(HttpMethod.Post, "/api/stok/hareketler",
            new StokHareketKaydet(Tarih, kart, _depo, 10m, null, "devir"));
        Assert.Equal(HttpStatusCode.Created, eklendi);
        Assert.Equal(10m, await Bakiye(kart));

        var id = hareket!.Data!.Id;
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await Gonder<object>(HttpMethod.Delete, $"/api/stok/hareketler/{id}")).Status);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await Gonder<object>(HttpMethod.Put, $"/api/stok/hareketler/{id}",
            new StokHareketKaydet(Tarih, kart, _depo, 1m, null, null))).Status);

        var (ters, tersKayit) = await Gonder<StokHareketDto>(HttpMethod.Post, $"/api/stok/hareketler/{id}/ters-kayit");
        Assert.Equal(HttpStatusCode.Created, ters);
        Assert.Equal(-10m, tersKayit!.Data!.Miktar);
        Assert.Equal(id, tersKayit.Data.TersKaydiId);
        Assert.Equal(0m, await Bakiye(kart));

        Assert.Equal(HttpStatusCode.Conflict, (await Gonder<StokHareketDto>(HttpMethod.Post, $"/api/stok/hareketler/{id}/ters-kayit")).Status);
        Assert.Equal(HttpStatusCode.Conflict, (await Gonder<StokHareketDto>(HttpMethod.Post, $"/api/stok/hareketler/{tersKayit.Data.Id}/ters-kayit")).Status);
    }

    [Fact]
    public async Task Komut_izni_ayri_denetlenir()
    {
        _izinler.Izinler.Clear();
        _izinler.Izinler.UnionWith([StokPermissions.TanimOkuma, StokPermissions.TanimYazma, StokPermissions.FisOkuma, StokPermissions.FisYazma]);

        var birim = await BirimOlustur("ADET");
        var kart = await KartOlustur("K1", birim);
        var fis = await FisOlustur(new MalzemeFisiSatiriKaydet(kart, 1m, birim));

        Assert.Equal(HttpStatusCode.Forbidden, (await Gonder<object>(HttpMethod.Post, $"/api/stok/malzeme-fisleri/{fis.Id}/onayla")).Status);
        Assert.Equal("stok.fis.onay", StokPermissions.FisOnay);
    }

    [Fact]
    public async Task Servis_uclari_yalnizca_servis_tokenini_kabul_eder_servis_tokeninin_modul_izni_yoktur()
    {
        var servis = ServiceIdentity.CreateToken(new JwtOptions { SecretKey = SecretKey }, "stok-api", TimeSpan.FromMinutes(5));
        async Task<HttpStatusCode> Durum(string url, string? token = null)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            if (token != null)
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await _client.SendAsync(request, Ct);
            return response.StatusCode;
        }

        var referans = $"/api/organizasyon/_servis/referans/Depo/{_depo}";
        var sorgu = $"/api/stok/_servis/sorgular/stok-bakiyesi?stokKartiId={Guid.NewGuid()}&depoId={_depo}";

        // Kullanıcı token'ı (tüm izinleri olsa bile) servis uçlarını açmaz
        Assert.Equal(HttpStatusCode.Forbidden, await Durum(referans));
        Assert.Equal(HttpStatusCode.Forbidden, await Durum(sorgu));

        // Servis token'ı servis uçlarını açar
        Assert.Equal(HttpStatusCode.OK, await Durum(referans, servis));
        Assert.Equal(HttpStatusCode.OK, await Durum(sorgu, servis));

        // ... ama modül uçlarında hiçbir izni yoktur
        Assert.Equal(HttpStatusCode.Forbidden, await Durum("/api/organizasyon/depolar", servis));
    }

    [Fact]
    public async Task Modul_openapi_dokumani_uretilen_uclari_icerir()
    {
        var json = await _client.GetStringAsync("/openapi/stok.json", Ct);

        Assert.Contains("\"/api/stok/birimler/{id}\"", json);
        Assert.Contains("\"/api/stok/malzeme-fisleri/{id}/onayla\"", json);
        Assert.Contains("\"/api/stok/hareketler/{id}/ters-kayit\"", json);
        Assert.Contains("\"/api/stok/stok-bakiyeler\"", json);
        Assert.Contains("Stok Yönetimi API", json);
        Assert.DoesNotContain("/api/organizasyon/", json);
    }

    [Fact]
    public void Tasarim_zamani_fabrikasi_postgresql_semasini_konvansiyonlarla_uretir()
    {
        // dotnet ef migrations add bu fabrikayı kullanır; script üretmek bağlantı açmaz
        using var db = new StokDbContextDesignTimeFactory().CreateDbContext([]);
        var script = db.Database.GenerateCreateScript();

        Assert.Contains("CREATE TABLE stok.malzeme_fisi (", script);
        Assert.Contains("CREATE TABLE stok.malzeme_fisi_satiri (", script);
        Assert.Contains("CREATE TABLE stok.stok_bakiye (", script);
        Assert.Contains("CREATE TABLE stok.number_series (", script);
        Assert.Contains("CREATE TABLE stok.outbox_messages (", script);
        Assert.Contains("created_at timestamp with time zone NOT NULL", script);
        Assert.Contains("CREATE UNIQUE INDEX ix_birim_kod ON stok.birim (kod) WHERE is_deleted = false;", script);
        Assert.Contains("CREATE UNIQUE INDEX ix_malzeme_fisi_numara ON stok.malzeme_fisi (numara);", script);
        Assert.DoesNotContain("xmin", script); // sistem kolonu: oluşturulmaz

        // PostgreSQL'de her aggregate xmin ile iyimser kilitlenir; InMemory'de bu gölge özellik yoktur
        var token = db.Model.FindEntityType(typeof(Domain.MalzemeFisi))!.FindProperty(ModuleDbContext.ConcurrencyTokenProperty);
        Assert.True(token!.IsConcurrencyToken);
        using var scope = _app.Services.CreateScope();
        var inMemory = scope.ServiceProvider.GetRequiredService<StokDbContext>();
        Assert.Null(inMemory.Model.FindEntityType(typeof(Domain.MalzemeFisi))!.FindProperty(ModuleDbContext.ConcurrencyTokenProperty));
    }

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _app.DisposeAsync();
    }
}
