using Microsoft.EntityFrameworkCore;

namespace USBS.Modules.Stok.Application
{
    /// <summary>Sorgu gövdeleri (elle yazılır). Bakiye StokBakiye projeksiyonundan okunur.</summary>
    internal sealed partial class StokSorgulari
    {
        public partial Task<decimal> StokBakiyesiAsync(Guid stokKartiId, Guid depoId, CancellationToken ct) =>
            Db.StokBakiyeler.AsNoTracking()
                .Where(b => b.StokKartiId == stokKartiId && b.DepoId == depoId)
                .Select(b => b.Miktar)
                .FirstOrDefaultAsync(ct);
    }
}
