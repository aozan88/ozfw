using USBS.Common.Dtos.BaseDtos;

namespace Ortak.API.ViewModels
{
    public class SistemTanimTipiVM : BaseVM
    {
        public string TanimTipiAdi { get; set; } = null!;
        public string Aciklama { get; set; } = null!;
        public int Sira { get; set; }
    }
}
