using OzFwBaseModels;

namespace USBS.Common.Dtos.OrtakDtos
{
    public class SistemTanimTipiDto : BaseDto
    {
        public string TanimTipiAdi { get; set; } = null!;
        public string Aciklama { get; set; } = null!;
    }
}
