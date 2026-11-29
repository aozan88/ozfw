using OzFwBaseModels;

namespace USBS.Common.Dtos.OrtakDtos
{
    public class SistemTanimDto : BaseDto
    {
        public string TanimAdi { get; set; } = null!;
        public Guid TanimTipiId { get; set; }
        public Guid? UstTanimId { get; set; }
        public string KisaAd { get; set; } = null!;
        public string TanimKodu { get; set; } = null!;
        public string Aciklama { get; set; } = null!;
        public int Sira { get; set; }
    }
}
