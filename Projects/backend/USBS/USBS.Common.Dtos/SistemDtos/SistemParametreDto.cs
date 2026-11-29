using USBS.Common.Dtos.BaseDtos;

namespace USBS.Common.Dtos.SistemDtos
{
    public class SistemParametreDto : BaseDto
    {
        public string ParametreAdi { get; set; } = null!;
        public Guid UstParametreId { get; set; }
        public Guid ParametreTipiId { get; set; }
        public string ParametreDegerTipi { get; set; } = null!;
        public string ParametreKodu { get; set; } = null!;
        public string ParametreDeger { get; set; } = null!;
        public string Aciklama { get; set; } = null!;
        public new int Durum { get; set; }
        public bool? BagimlilikVarMi { get; set; }
    }
}
