using OzFw.Modular;

namespace USBS.Modules.Stok.Domain
{
    /// <summary>
    /// MalzemeFisi için elle yazılan iş kuralları. Bu dosya bir kez oluşturulur, sonra sizindir; üretici dokunmaz.
    /// Komut kancaları (gövde yazılmazsa derleyici çağrıyı kaldırır):
    /// <c>partial void OnaylaKurallari(ref Result sonuc)</c>, <c>partial void OnaylaSonrasi()</c>
    /// <c>partial void IptalKurallari(ref Result sonuc)</c>, <c>partial void IptalSonrasi()</c>
    /// </summary>
    internal sealed partial class MalzemeFisi
    {
    }
}
