namespace USBS.Common.Domain
{
    public class SistemTanim : BaseEntity
    {
        public string TanimAdi { get; set; } = null!;
        public Guid TanimTipiId { get; set; }
        public Guid UstTanimId { get; set; }
        public string KisaAd { get; set; } = null!;
        public string TanimKodu { get; set; } = null!;
        public int Sira { get; set; }
        public string Aciklama{ get; set; } = null!;

        public virtual SistemTanimTipi TanimTipi {  get; set; } = null!;   
    }
}
