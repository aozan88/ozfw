using OzFw.Modular;

namespace USBS.Modules.Stok.Application
{
    /// <summary>
    /// StokHareketServisi için elle yazılan kurallar. Bu dosya bir kez oluşturulur, sonra sizindir; üretici dokunmaz.
    /// Örnek:
    /// <code>
    /// partial void KaydetKurallari(Guid? id, StokHareketKaydet istek, ref Error? hata)
    /// {
    ///     // if (...) hata = Error.Validation("stok.stok-hareket.kural", "Açıklama");
    /// }
    /// </code>
    /// </summary>
    internal sealed partial class StokHareketServisi
    {
    }
}
