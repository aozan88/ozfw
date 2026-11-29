namespace USBS.Common.Domain
{
    public class SistemTanimTipi : BaseEntity
    {
        public string TanimTipiAdi { get; set; } = null!;
        public string Aciklama{ get; set; } = null!;

        public virtual List<SistemTanim> SistemTanims { get; set; } = new List<SistemTanim>();
    }
}
