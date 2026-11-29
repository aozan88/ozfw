using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using USBS.Modules.Stok.Contracts;

namespace USBS.Modules.Stok.Application.Handlers
{
    /// <summary>
    /// İptal edilen fişin hareketlerini ters kayıtla geri alır (onaylanmadan iptal edilen fişin hareketi yoktur).
    /// Elle yazılan kural; üretilmiş HandleAsync inbox kaydıyla birlikte tek SaveChanges yapar.
    /// </summary>
    internal sealed partial class FisIptalHareketleri
    {
        private async partial Task IsleAsync(MalzemeFisiIptalEdildi olay, CancellationToken ct)
        {
            var hareketler = Services.GetRequiredService<StokHareketServisi>();
            var kaynaklar = await Db.StokHareketler
                .Where(h => h.KaynakBelgeId == olay.MalzemeFisiId && h.TersKaydiId == null)
                .Select(h => h.Id)
                .ToListAsync(ct);

            foreach (var id in kaynaklar)
            {
                var sonuc = await hareketler.TersKaydiEkleAsync(id, ct);
                if (sonuc.IsFailure)
                    throw new InvalidOperationException($"Hareket {id} ters çevrilemedi: {sonuc.Error!.Message}");
            }
        }
    }
}
