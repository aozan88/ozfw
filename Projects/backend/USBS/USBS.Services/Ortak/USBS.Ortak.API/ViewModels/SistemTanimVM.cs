using USBS.Common.Dtos.BaseDtos;

namespace Ortak.API.ViewModels
{
    public class SistemTanimVM : BaseVM
    {
        public string TanimAdi { get; set; } = null!;
        public Guid TanimTipiId { get; set; }
        public string KisaAd { get; set; } = null!;
        public string TanimKodu { get; set; } = null!;
        public string Aciklama { get; set; } = null!;
        public int Sira { get; set; }
    }
}
