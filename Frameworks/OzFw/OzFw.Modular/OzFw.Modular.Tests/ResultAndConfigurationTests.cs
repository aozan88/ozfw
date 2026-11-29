using Microsoft.Extensions.Configuration;
using OzFw.Modular.Persistence;
using OzFw.Modular.Web;

namespace OzFw.Modular.Tests;

public class ResultAndConfigurationTests
{
    private static Result<int> Bol(int a, int b) =>
        b == 0 ? Error.Validation("bolme.sifir", "Sıfıra bölünemez.") : a / b;

    [Fact]
    public void Result_ortulu_donusumleri()
    {
        Assert.Equal(5, Bol(10, 2).Value);

        var hata = Bol(1, 0);
        Assert.True(hata.IsFailure);
        Assert.Equal(ErrorType.Validation, hata.Error!.Type);
        Assert.Throws<InvalidOperationException>(() => hata.Value);
    }

    [Theory]
    [InlineData(ErrorType.Validation, 400)]
    [InlineData(ErrorType.NotFound, 404)]
    [InlineData(ErrorType.Conflict, 409)]
    [InlineData(ErrorType.Forbidden, 403)]
    [InlineData(ErrorType.Failure, 422)]
    public void Hata_tipi_http_durumuna_eslenir(ErrorType type, int status) =>
        Assert.Equal(status, ApiResponse.StatusCodeFor(type));

    private static IConfiguration Config(params (string Key, string Value)[] values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values.Select(v => new KeyValuePair<string, string?>(v.Key, v.Value)))
            .Build();

    [Fact]
    public void Baglanti_dizesi_once_modulun_kendisinden_sonra_Defaulttan_cozulur()
    {
        var config = Config(("ConnectionStrings:Default", "ortak"), ("ConnectionStrings:Uretim", "ayri"));

        Assert.Equal("ayri", PersistenceExtensions.ResolveConnectionString(config, "Uretim"));
        Assert.Equal("ortak", PersistenceExtensions.ResolveConnectionString(config, "Stok"));
    }

    [Fact]
    public void Baglanti_dizesi_yoksa_anlasilir_hata_verir()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => PersistenceExtensions.ResolveConnectionString(Config(), "Stok"));
        Assert.Contains("ConnectionStrings:Stok", ex.Message);

        Assert.Throws<InvalidOperationException>(() =>
            PersistenceExtensions.ResolveConnectionString(Config(("ConnectionStrings:Default", "x")), "Stok", "Raporlama"));
    }
}
