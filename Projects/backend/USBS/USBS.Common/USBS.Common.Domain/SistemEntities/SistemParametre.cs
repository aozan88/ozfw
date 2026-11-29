namespace USBS.Common.Domain
{
    public class SistemParametre : BaseEntity
    {
        public string ParametreAdi { get; set; } = null!;
        public Guid UstParametreId { get; set; }
        public Guid ParametreTipiId { get; set; }
        public string ParametreDegerTipi { get; set; } = null!;
        public string ParametreKodu { get; set; } = null!;
        public string ParametreDeger { get; set; } = null!;
        public string Aciklama{ get; set; } = null!;
        public bool? BagimlilikVarMi { get; set; }
    }
}
