using OzFw.Modular;

namespace USBS.Modules.Stok.Application
{
    /// <summary>
    /// BirimServisi için elle yazılan kurallar. Bu dosya bir kez oluşturulur, sonra sizindir; üretici dokunmaz.
    /// Örnek:
    /// <code>
    /// partial void KaydetKurallari(Guid? id, BirimKaydet istek, ref Error? hata)
    /// {
    ///     // if (...) hata = Error.Validation("stok.birim.kural", "Açıklama");
    /// }
    /// </code>
    /// </summary>
    internal sealed partial class BirimServisi
    {
    }
}
