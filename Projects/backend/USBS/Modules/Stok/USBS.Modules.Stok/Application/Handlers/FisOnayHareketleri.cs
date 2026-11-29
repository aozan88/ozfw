using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using USBS.Modules.Stok.Contracts;

namespace USBS.Modules.Stok.Application.Handlers
{
    /// <summary>
    /// Onaylanan malzeme fişinin her satırı için stok hareketi yazar (defter + StokBakiye projeksiyonu).
    /// Elle yazılan kural; üretilmiş HandleAsync inbox kaydıyla birlikte tek SaveChanges yapar.
    /// </summary>
    internal sealed partial class FisOnayHareketleri
    {
        private async partial Task IsleAsync(MalzemeFisiOnaylandi olay, CancellationToken ct)
        {
            var fis = await Db.MalzemeFisiler.Include(f => f.Satirlar).FirstAsync(f => f.Id == olay.MalzemeFisiId, ct);
            var hareketler = Services.GetRequiredService<StokHareketServisi>();

            foreach (var satir in fis.Satirlar.OrderBy(s => s.Sira))
            {
                var sonuc = await hareketler.EkleAsync(
                    new StokHareketKaydet(fis.Tarih, satir.StokKartiId, fis.DepoId, satir.Miktar, fis.Id, $"{fis.Numara} onayı"), ct);
                if (sonuc.IsFailure)
                    throw new InvalidOperationException($"{fis.Numara}: stok hareketi yazılamadı: {sonuc.Error!.Message}");
            }
        }
    }
}
